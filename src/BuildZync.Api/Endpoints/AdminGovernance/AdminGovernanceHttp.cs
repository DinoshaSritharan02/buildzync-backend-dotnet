using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Api.Endpoints.ActiveProject;
using System.Security.Cryptography;
using System.Text;

namespace BuildZync.Api.Endpoints.AdminGovernance;

/// <summary>Shared Admin governance HTTP helpers supporting real M1 Admin MFA sessions and test synthetic fixtures.</summary>
internal static class AdminGovernanceHttp
{
    public static (ActorContext? Actor, IResult? Error) ResolveAdminActor(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory)
    {
        var actorGate = TryResolveAuthenticatedJwtActor(httpContext)
            ?? SyntheticActorEndpointGate.ResolveActor(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return actorGate;

        var decision = GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
            GovernancePrincipal.FromActor(actorGate.Actor!));

        if (!decision.Allowed)
            return (null, AuthFailure(decision));

        return (actorGate.Actor, null);
    }

    public static (ActorContext? Actor, IAdminGovernanceWorkspace? Workspace, IResult? Error)
        ResolveAdminWorkspace(
            HttpContext httpContext,
            ISyntheticActorContextFactory actorFactory,
            IServiceProvider services,
            bool requireWrite = false)
    {
        var actorGate = TryResolveAuthenticatedJwtActor(httpContext)
            ?? SyntheticActorEndpointGate.ResolveActor(httpContext, actorFactory);
        if (actorGate.Error is not null)
            return (null, null, actorGate.Error);

        var decision = requireWrite
            ? GovernanceAuthorizationEvaluator.EvaluateGovernanceWrite(
                GovernancePrincipal.FromActor(actorGate.Actor!))
            : GovernanceAuthorizationEvaluator.EvaluateMetadataRead(
                GovernancePrincipal.FromActor(actorGate.Actor!));

        if (!decision.Allowed)
            return (null, null, AuthFailure(decision));

        var workspace = services.GetService<IAdminGovernanceWorkspace>();
        if (workspace is null)
        {
            return (null, null, Results.Json(
                new
                {
                    title = "Service Unavailable",
                    status = StatusCodes.Status503ServiceUnavailable,
                    detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        return (actorGate.Actor, workspace, null);
    }

    private static (ActorContext? Actor, IResult? Error)? TryResolveAuthenticatedJwtActor(HttpContext httpContext)
    {
        var principal = httpContext.User;
        if (principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var userId = principal.FindFirst("sub")?.Value;
        var sessionFamilyId = principal.FindFirst("sid")?.Value;
        var resolver = httpContext.RequestServices.GetService<IActiveSessionStateResolver>();
        if (string.IsNullOrWhiteSpace(userId) || string.IsNullOrWhiteSpace(sessionFamilyId) || resolver is null)
        {
            return (null, AuthFailure(new GovernanceAuthDecision(false, GovernanceAuthFailure.SessionInactive, "Session resolver unavailable.")));
        }

        var active = resolver.ResolveAsync(userId, sessionFamilyId, httpContext.RequestAborted).AsTask().GetAwaiter().GetResult();
        if (active is null)
        {
            return (null, AuthFailure(new GovernanceAuthDecision(false, GovernanceAuthFailure.SessionInactive, "Session is revoked or inactive.")));
        }

        var role = active.AccountCategory switch
        {
            AccountCategories.PlatformAdmin => ActorRole.PlatformAdmin,
            AccountCategories.ProjectOwner => ActorRole.ProjectOwner,
            AccountCategories.ContractorPm => ActorRole.ContractorPm,
            AccountCategories.SiteSupervisor => ActorRole.SiteSupervisor,
            _ => (ActorRole)0
        };
        if (role == 0)
        {
            return (null, AuthFailure(new GovernanceAuthDecision(false, GovernanceAuthFailure.RoleDenied, "Account category cannot access governance.")));
        }

        var userGuid = Guid.TryParse(userId, out var parsed)
            ? parsed
            : new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(userId))[..16]);
        var mfaVerified = string.Equals(principal.FindFirst("amr")?.Value, "mfa", StringComparison.Ordinal);

        return (new ActorContext(userGuid, role, null, [], mfaVerified), null);
    }

    public static IResult AuthFailure(GovernanceAuthDecision decision)
    {
        var status = decision.Failure switch
        {
            GovernanceAuthFailure.Unauthenticated => StatusCodes.Status401Unauthorized,
            GovernanceAuthFailure.MfaRequired => StatusCodes.Status403Forbidden,
            GovernanceAuthFailure.RoleDenied => StatusCodes.Status403Forbidden,
            GovernanceAuthFailure.ActorSuspended => StatusCodes.Status403Forbidden,
            GovernanceAuthFailure.SessionInactive => StatusCodes.Status401Unauthorized,
            GovernanceAuthFailure.ResourceHidden => StatusCodes.Status404NotFound,
            _ => StatusCodes.Status403Forbidden
        };

        return Results.Json(
            new
            {
                title = "Admin governance denied",
                status,
                code = decision.Failure.ToString(),
                detail = decision.Reason
            },
            statusCode: status);
    }

    public static IResult DomainFailure(AdminGovernanceError error)
    {
        var status = error.Code switch
        {
            AdminGovernanceErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            AdminGovernanceErrorCode.MfaRequired => StatusCodes.Status403Forbidden,
            AdminGovernanceErrorCode.ActorSuspended => StatusCodes.Status403Forbidden,
            AdminGovernanceErrorCode.UnauthorizedWrite => StatusCodes.Status403Forbidden,
            AdminGovernanceErrorCode.PrivilegeEscalationDenied => StatusCodes.Status403Forbidden,
            AdminGovernanceErrorCode.FeatureGated => StatusCodes.Status403Forbidden,
            AdminGovernanceErrorCode.StaleVersion => StatusCodes.Status409Conflict,
            AdminGovernanceErrorCode.InvalidState => StatusCodes.Status409Conflict,
            AdminGovernanceErrorCode.PayloadImmutable => StatusCodes.Status409Conflict,
            AdminGovernanceErrorCode.DuplicateDelivery => StatusCodes.Status409Conflict,
            AdminGovernanceErrorCode.SelfRestrictionDenied => StatusCodes.Status409Conflict,
            AdminGovernanceErrorCode.InvalidTarget => StatusCodes.Status409Conflict,
            AdminGovernanceErrorCode.AuditImmutable => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Admin governance rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    public static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);
}
