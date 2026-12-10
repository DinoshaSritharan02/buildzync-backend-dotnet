using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared Active Project claim list endpoint and claim resolution/validation helpers.
/// </summary>
public static class ActiveProjectClaimSharedEndpoints
{
    public static IEndpointRouteBuilder MapSharedClaimEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/claims", ListClaims)
            .WithName("ListClaims")
            .WithTags(ActiveProjectRoleTags.Shared)
            .WithSummary("List claims; Owner sees submitted/decided only (no Draft leakage).");

        return app;
    }

    private static async Task<IResult> ListClaims(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IClaimWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var items = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            var ownerView = items
                .Select(c => projection.Project(gate.Actor, c))
                .Where(dto => dto is not null)
                .Select(dto => dto!)
                .ToList();
            return Results.Ok(ownerView);
        }

        return Results.Ok(items.Select(projection.ToSummary).ToList());
    }

    internal static async Task<(
        ActorContext? Actor,
        MilestoneClaim? Claim,
        IClaimWorkspace? Workspace,
        IResult? Error)> ResolveClaimAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid claimId,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        var workspace = services.GetService<IClaimWorkspace>();
        if (workspace is null)
            return (null, null, null, ActiveProjectHttpHelpers.Unavailable());

        var claim = await workspace.GetAsync(projectId, claimId, gate.Actor!, cancellationToken);
        if (claim is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, claim, workspace, null);
    }

    internal static bool TryParseEligibleLine(
        ClaimEligibleLineRequest line,
        out ClaimEligibilitySource? source,
        out string? error)
    {
        source = null;
        error = null;

        if (!Enum.TryParse<ClaimLineSourceType>(line.SourceType, ignoreCase: true, out var sourceType))
        {
            error = $"Unknown source type '{line.SourceType}'.";
            return false;
        }

        if (!Enum.TryParse<ClaimLineCategory>(line.Category, ignoreCase: true, out var category))
        {
            error = $"Unknown line category '{line.Category}'.";
            return false;
        }

        source = new ClaimEligibilitySource(
            sourceType,
            line.SourceId,
            category,
            line.EligibleAmountMinorUnits,
            line.IsEligible,
            line.Description);
        return true;
    }

    internal static IResult FinFailure(FinanceError error)
    {
        var status = error.Code switch
        {
            FinanceErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            FinanceErrorCode.MoneyTransferDenied => StatusCodes.Status403Forbidden,
            FinanceErrorCode.InvalidState => StatusCodes.Status409Conflict,
            FinanceErrorCode.StaleVersion => StatusCodes.Status409Conflict,
            FinanceErrorCode.DuplicateClaimSource => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return ActiveProjectHttpHelpers.DomainError(
            "Claim mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
