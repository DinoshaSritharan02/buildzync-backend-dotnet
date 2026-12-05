using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner claim review, approval/rejection decision, and finance summary endpoints.
/// Records only — BuildZync never transfers money in-app.
/// </summary>
public static class OwnerClaimEndpoints
{
    public static IEndpointRouteBuilder MapOwnerClaimEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/decision",
                DecideClaim)
            .WithName("DecideClaim")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner approves or rejects a submitted claim (rejection reason required).");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}",
                GetOwnerClaim)
            .WithName("GetOwnerClaim")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner reads a submitted/decided claim projection.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/begin-review",
                BeginClaimReview)
            .WithName("BeginClaimOwnerReview")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner marks a Submitted claim as OwnerReview (idempotent if already reviewing).");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/finance/summary",
                GetOwnerFinanceSummary)
            .WithName("GetOwnerFinanceSummary")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner finance totals from baseline contract + unique adjustments + claims.");

        return app;
    }

    private static async Task<IResult> DecideClaim(
        Guid projectId,
        Guid claimId,
        ClaimVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectClaimSharedEndpoints.ResolveClaimAsync(
            httpContext, actorFactory, services, projectId, claimId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may decide claims.");

        if (request is null || string.IsNullOrWhiteSpace(request.Decision))
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion and decision (Approve|Reject) are required.");

        FinanceResult<MilestoneClaim> decided;
        if (string.Equals(request.Decision, "Approve", StringComparison.OrdinalIgnoreCase))
        {
            decided = ClaimService.Approve(
                ctx.Actor, ctx.Claim!, request.ExpectedRowVersion, DateTimeOffset.UtcNow);
        }
        else if (string.Equals(request.Decision, "Reject", StringComparison.OrdinalIgnoreCase))
        {
            decided = ClaimService.Reject(
                ctx.Actor,
                ctx.Claim!,
                request.RejectionReason ?? string.Empty,
                request.ExpectedRowVersion,
                DateTimeOffset.UtcNow);
        }
        else
        {
            return ActiveProjectHttpHelpers.BadRequest($"Unknown decision '{request.Decision}'. Use Approve or Reject.");
        }

        if (!decided.IsSuccess)
            return ActiveProjectClaimSharedEndpoints.FinFailure(decided.Error!);

        ctx.Workspace!.Save(decided.Value!);
        return Results.Ok(projection.Project(ctx.Actor, decided.Value!));
    }

    private static async Task<IResult> GetOwnerClaim(
        Guid projectId,
        Guid claimId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectClaimSharedEndpoints.ResolveClaimAsync(
            httpContext, actorFactory, services, projectId, claimId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may use Owner claim projections.");

        var dto = projection.Project(ctx.Actor, ctx.Claim!);
        return dto is null ? Results.NotFound() : Results.Ok(dto);
    }

    private static async Task<IResult> BeginClaimReview(
        Guid projectId,
        Guid claimId,
        ClaimVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectClaimSharedEndpoints.ResolveClaimAsync(
            httpContext, actorFactory, services, projectId, claimId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may begin claim review.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required.");

        var reviewing = ClaimService.BeginOwnerReview(
            ctx.Actor, ctx.Claim!, request.ExpectedRowVersion);
        if (!reviewing.IsSuccess)
            return ActiveProjectClaimSharedEndpoints.FinFailure(reviewing.Error!);

        ctx.Workspace!.Save(reviewing.Value!);
        return Results.Ok(projection.Project(ctx.Actor, reviewing.Value!));
    }

    private static async Task<IResult> GetOwnerFinanceSummary(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may load finance summary.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var claims = services.GetService<IClaimWorkspace>();
        var variations = services.GetService<IVariationWorkspace>();
        if (claims is null || variations is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var claimRows = await claims.ListAsync(projectId, gate.Actor, cancellationToken);
        var ownerClaims = claimRows
            .Where(c => c.Status is not ClaimStatus.Draft)
            .ToList();
        var adjustments = await variations.ListAdjustmentsAsync(projectId, cancellationToken);

        return Results.Ok(new OwnerFinanceSummaryDto(
            projectId,
            snapshot.ContractValue ?? MoneyAmountDto.Lkr(0),
            adjustments.Sum(a => a.AmountMinorUnits),
            ownerClaims.Sum(c => c.TotalClaimedMinorUnits),
            ownerClaims.Count,
            adjustments.Count));
    }
}
