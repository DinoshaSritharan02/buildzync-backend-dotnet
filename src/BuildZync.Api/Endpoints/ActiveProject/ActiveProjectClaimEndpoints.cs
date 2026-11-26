using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-8 claim HTTP: draft → eligible lines → submit → Owner decision.
/// Records only — BuildZync never transfers money in-app.
/// </summary>
public static class ActiveProjectClaimEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectClaimEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/claims", ListClaims)
            .WithName("ListClaims")
            .WithTags("ActiveProject")
            .WithSummary("List claims; Owner sees submitted/decided only (no Draft leakage).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims",
                CreateClaim)
            .WithName("CreateClaim")
            .WithTags("ActiveProject")
            .WithSummary("PM creates a claim draft with optional first eligible line.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/submit",
                SubmitClaim)
            .WithName("SubmitClaim")
            .WithTags("ActiveProject")
            .WithSummary("PM submits a Draft claim for Owner review.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/decision",
                DecideClaim)
            .WithName("DecideClaim")
            .WithTags("ActiveProject")
            .WithSummary("Owner approves or rejects a submitted claim (rejection reason required).");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}",
                GetOwnerClaim)
            .WithName("GetOwnerClaim")
            .WithTags("ActiveProject")
            .WithSummary("Owner reads a submitted/decided claim projection.");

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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IClaimWorkspace>();
        if (workspace is null)
            return Unavailable();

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

    private static async Task<IResult> CreateClaim(
        Guid projectId,
        ClaimCreateRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may create claims.");

        if (request is null)
            return BadRequest("Request body is required.");

        if (!Enum.TryParse<ClaimType>(request.ClaimType, ignoreCase: true, out var claimType))
            return BadRequest($"Unknown claim type '{request.ClaimType}'.");

        var workspace = services.GetService<IClaimWorkspace>();
        if (workspace is null)
            return Unavailable();

        var created = ClaimService.CreateDraft(
            gate.Actor,
            projectId,
            request.ClaimNumber,
            claimType,
            request.MilestoneId,
            DateTimeOffset.UtcNow);

        if (!created.IsSuccess)
            return FinFailure(created.Error!);

        var claim = created.Value!;
        if (request.Line is not null)
        {
            if (!TryParseEligibleLine(request.Line, out var source, out var parseError))
                return BadRequest(parseError!);

            var existing = await workspace.ListAsync(projectId, gate.Actor, cancellationToken);
            var withLine = ClaimService.AddEligibleLine(
                gate.Actor, claim, source!, existing, DateTimeOffset.UtcNow);
            if (!withLine.IsSuccess)
                return FinFailure(withLine.Error!);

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
        var ctx = await ResolveClaim(
            httpContext, actorFactory, services, projectId, claimId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may submit claims.");

        if (request is null)
            return BadRequest("expectedRowVersion is required.");

        var submitted = ClaimService.Submit(
            ctx.Actor, ctx.Claim!, request.ExpectedRowVersion, DateTimeOffset.UtcNow);
        if (!submitted.IsSuccess)
            return FinFailure(submitted.Error!);

        ctx.Workspace!.Save(submitted.Value!);
        return Results.Ok(projection.ToSummary(submitted.Value!));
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
        var ctx = await ResolveClaim(
            httpContext, actorFactory, services, projectId, claimId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may decide claims.");

        if (request is null || string.IsNullOrWhiteSpace(request.Decision))
            return BadRequest("expectedRowVersion and decision (Approve|Reject) are required.");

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
            return BadRequest($"Unknown decision '{request.Decision}'. Use Approve or Reject.");
        }

        if (!decided.IsSuccess)
            return FinFailure(decided.Error!);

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
        var ctx = await ResolveClaim(
            httpContext, actorFactory, services, projectId, claimId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may use Owner claim projections.");

        var dto = projection.Project(ctx.Actor, ctx.Claim!);
        return dto is null ? Results.NotFound() : Results.Ok(dto);
    }

    private static bool TryParseEligibleLine(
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

    private static async Task<(
        ActorContext? Actor,
        MilestoneClaim? Claim,
        IClaimWorkspace? Workspace,
        IResult? Error)> ResolveClaim(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid claimId,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        var workspace = services.GetService<IClaimWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var claim = await workspace.GetAsync(projectId, claimId, gate.Actor!, cancellationToken);
        if (claim is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, claim, workspace, null);
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveAssigned(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = SyntheticActorEndpointGate.ResolveActorAndProjectClient(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return (null, Results.NotFound());

        return (gate.Actor, null);
    }

    private static IResult FinFailure(FinanceError error)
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

        return Results.Json(
            new
            {
                title = "Claim mutation rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);

    private static IResult Unavailable() =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
