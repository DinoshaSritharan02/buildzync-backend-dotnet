using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Infrastructure.Persistence;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project claim draft, line management, submission, and revision endpoints.
/// </summary>
public static class ContractorClaimEndpoints
{
    public static IEndpointRouteBuilder MapContractorClaimEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId}/claims",
                CreateClaim)
            .Accepts<ClaimCreateRequest>("application/json")
            .WithName("CreateClaim")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM creates a claim draft with optional first eligible line (GUID or prj_ project id).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/submit",
                SubmitClaim)
            .WithName("SubmitClaim")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM submits a Draft claim for Owner review.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}",
                GetContractorClaim)
            .WithName("GetContractorClaim")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM reads a claim summary including Draft lines totals.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/open-revision",
                OpenClaimRevision)
            .WithName("OpenClaimRevisionAfterRejection")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM opens a new Draft claim version after Owner rejection (prior claim immutable).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/lines",
                AddClaimLine)
            .WithName("AddClaimEligibleLine")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM adds an eligible line to a Draft claim (no duplicate sources).");

        return app;
    }

    private static async Task<IResult> CreateClaim(
        string projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(projectId, out var projectGuid))
        {
            var db = services.GetRequiredService<BuildZyncDbContext>();
            return await ContractorOperationsEndpoints.SubmitMilestoneClaim(projectId, httpContext, db, cancellationToken);
        }

        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectGuid, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may create claims.");

        var (request, readError) = await ActiveProjectHttpHelpers.ReadJsonAsync<ClaimCreateRequest>(
            httpContext.Request, cancellationToken);
        if (readError is not null)
            return readError;

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (!Enum.TryParse<ClaimType>(request.ClaimType, ignoreCase: true, out var claimType))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown claim type '{request.ClaimType}'.");

        var workspace = services.GetService<IClaimWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var created = ClaimService.CreateDraft(
            gate.Actor,
            projectGuid,
            request.ClaimNumber,
            claimType,
            request.MilestoneId,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return ActiveProjectClaimSharedEndpoints.FinFailure(created.Error!);

        var claim = created.Value!;
        if (request.Line is not null)
        {
            if (!ActiveProjectClaimSharedEndpoints.TryParseEligibleLine(request.Line, out var source, out var parseError))
                return ActiveProjectHttpHelpers.BadRequest(parseError!);

            var existing = await workspace.ListAsync(projectGuid, gate.Actor, cancellationToken);
            var withLine = ClaimService.AddEligibleLine(
                gate.Actor, claim, source!, existing, DateTimeOffset.UtcNow);
            if (!withLine.IsSuccess)
                return ActiveProjectClaimSharedEndpoints.FinFailure(withLine.Error!);

            claim = withLine.Value!;
        }

        workspace.Save(claim);
        return Results.Ok(projection.ToSummary(claim));
    }

    private static async Task<IResult> SubmitClaim(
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

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may submit claims.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required.");

        var submitted = ClaimService.Submit(
            ctx.Actor, ctx.Claim!, request.ExpectedRowVersion, DateTimeOffset.UtcNow);
        if (!submitted.IsSuccess)
            return ActiveProjectClaimSharedEndpoints.FinFailure(submitted.Error!);

        ctx.Workspace!.Save(submitted.Value!);
        return Results.Ok(projection.ToSummary(submitted.Value!));
    }

    private static async Task<IResult> GetContractorClaim(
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

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may use contractor claim projections.");

        return Results.Ok(projection.ToSummary(ctx.Claim!));
    }

    private static async Task<IResult> OpenClaimRevision(
        Guid projectId,
        Guid claimId,
        ClaimOpenRevisionRequest? request,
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

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may open a claim revision.");

        if (request is null || string.IsNullOrWhiteSpace(request.NewClaimNumber))
            return ActiveProjectHttpHelpers.BadRequest("newClaimNumber is required.");

        var revised = ClaimService.OpenRevisionAfterRejection(
            ctx.Actor,
            ctx.Claim!,
            request.NewClaimNumber,
            DateTimeOffset.UtcNow);

        if (!revised.IsSuccess)
            return ActiveProjectClaimSharedEndpoints.FinFailure(revised.Error!);

        ctx.Workspace!.Save(revised.Value!);
        return Results.Ok(projection.ToSummary(revised.Value!));
    }

    private static async Task<IResult> AddClaimLine(
        Guid projectId,
        Guid claimId,
        ClaimEligibleLineRequest? request,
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

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may add claim lines.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Eligible line body is required.");

        if (!ActiveProjectClaimSharedEndpoints.TryParseEligibleLine(request, out var source, out var parseError))
            return ActiveProjectHttpHelpers.BadRequest(parseError!);

        var existing = await ctx.Workspace!.ListAsync(projectId, ctx.Actor, cancellationToken);
        var withLine = ClaimService.AddEligibleLine(
            ctx.Actor, ctx.Claim!, source!, existing, DateTimeOffset.UtcNow);
        if (!withLine.IsSuccess)
            return ActiveProjectClaimSharedEndpoints.FinFailure(withLine.Error!);

        ctx.Workspace.Save(withLine.Value!);
        return Results.Ok(projection.ToSummary(withLine.Value!));
    }
}
