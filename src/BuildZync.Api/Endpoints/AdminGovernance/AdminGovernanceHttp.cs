using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Api.Endpoints.ActiveProject;

namespace BuildZync.Api.Endpoints.AdminGovernance;

/// <summary>Shared Admin governance HTTP helpers (synthetic MFA until Dev1 session/MFA wiring).</summary>
internal static class AdminGovernanceHttp
{
    public static (ActorContext? Actor, IResult? Error) ResolveAdminActor(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory)
    {
        var actorGate = SyntheticActorEndpointGate.ResolveActor(httpContext, actorFactory);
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
        var actorGate = SyntheticActorEndpointGate.ResolveActor(httpContext, actorFactory);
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
