using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.DecisionsVariations;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Common;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project variation draft, proposal, baseline application, and contract adjustment endpoints.
/// </summary>
public static class ContractorVariationEndpoints
{
    public static IEndpointRouteBuilder MapContractorVariationEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId}/variations",
                CreateVariation)
            .Accepts<VariationCreateRequest>("application/json")
            .WithName("CreateContractorVariation")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM creates a variation draft (GUID or prj_ project id).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/submit",
                ProposeVariation)
            .WithName("SubmitVariation")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM proposes a Draft variation to Owner (locks proposal version).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/apply-baseline",
                ApplyVariationBaseline)
            .WithName("ApplyVariationBaseline")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM applies an Owner-approved variation to the contract baseline once.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/record-implementation",
                ApplyVariationBaseline)
            .WithName("RecordVariationImplementation")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Record implementation after dual approval (register synonym of apply-baseline).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/variations/{variationId:guid}/approve",
                ApplyVariationBaseline)
            .WithName("ApproveContractorVariation")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM countersign / baseline apply (register synonym of apply-baseline).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/contract-adjustments",
                ListContractAdjustments)
            .WithName("ListContractAdjustments")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists append-only contract baseline adjustments for the project.");

        return app;
    }

    private static Task<IResult> CreateVariation(
        string projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(projectId, out var projectGuid))
        {
            var db = services.GetRequiredService<BuildZyncDbContext>();
            return ContractorOperationsEndpoints.CreateProjectVariation(projectId, httpContext, db, cancellationToken);
        }

        return ActiveProjectVariationSharedEndpoints.CreateVariationFromRequestBodyAsync(
            projectGuid, httpContext, actorFactory, projection, services, cancellationToken);
    }

    private static async Task<IResult> ProposeVariation(
        Guid projectId,
        Guid variationId,
        VariationVersionedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        VariationProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectVariationSharedEndpoints.ResolveVariationAsync(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may propose variations to Owner.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("expectedRowVersion is required.");

        var proposed = VariationService.ProposeToOwner(
            ctx.Actor, ctx.Variation!, request.ExpectedRowVersion, DateTimeOffset.UtcNow);
        if (!proposed.IsSuccess)
            return ActiveProjectVariationSharedEndpoints.VarFailure(proposed.Error!);

        ctx.Workspace!.Save(proposed.Value!);
        return Results.Ok(projection.Project(proposed.Value!));
    }

    private static async Task<IResult> ApplyVariationBaseline(
        Guid projectId,
        Guid variationId,
        VariationBaselineApplyRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectVariationSharedEndpoints.ResolveVariationAsync(
            httpContext, actorFactory, services, projectId, variationId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (ctx.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may apply an approved variation to baseline.");

        if (request is null || request.AgreementId == Guid.Empty)
            return ActiveProjectHttpHelpers.BadRequest("agreementId and expectedRowVersion are required.");

        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, ctx.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var currentValue = 0L;
        if (snapshot.ContractValue?.AmountMinorUnits is { Length: > 0 } raw &&
            long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            currentValue = parsed;
        }

        var existing = await ctx.Workspace!.ListAdjustmentsAsync(projectId, cancellationToken);
        var dbContext = services.GetService<BuildZyncDbContext>();
        var effectiveAgreementId = request.AgreementId;
        if (ctx.Workspace is not InMemoryVariationWorkspace &&
            dbContext is not null &&
            dbContext.Database.IsRelational())
        {
            var projCandidates = new[]
            {
                projectId.ToString("D"),
                projectId.ToString("N"),
                $"prj_{projectId:N}",
                $"prj_{projectId:D}"
            };
            var agCandidates = new[]
            {
                request.AgreementId.ToString("D"),
                request.AgreementId.ToString("N"),
                $"agr_{request.AgreementId:N}",
                $"agr_{request.AgreementId:D}"
            };
            var resolvedAgreementId = await dbContext.Set<BuildZync.Domain.Modules.Tender.Agreement>()
                .AsNoTracking()
                .Where(a => agCandidates.Contains(a.Id) || projCandidates.Contains(a.ProjectId))
                .Select(a => a.Id)
                .FirstOrDefaultAsync(cancellationToken);

            if (string.IsNullOrWhiteSpace(resolvedAgreementId))
            {
                return Results.Conflict(new
                {
                    title = "Variation adjustment blocked",
                    status = StatusCodes.Status409Conflict,
                    code = "VAR_AGREEMENT_REQUIRED",
                    detail = "A persisted Agreement record is required in the database before posting a contract baseline adjustment."
                });
            }

            effectiveAgreementId = ParseAgreementGuid(resolvedAgreementId);
        }

        var applied = VariationService.ApplyToBaseline(
            ctx.Actor,
            ctx.Variation!,
            effectiveAgreementId,
            currentValue,
            existing,
            request.ExpectedRowVersion,
            DateTimeOffset.UtcNow);

        if (!applied.IsSuccess)
            return ActiveProjectVariationSharedEndpoints.VarFailure(applied.Error!);

        ctx.Workspace.Save(applied.Value!.Variation);
        ctx.Workspace.SaveAdjustment(applied.Value.Adjustment);

        return Results.Ok(new VariationBaselineApplyReceiptDto(
            applied.Value.Variation.Id,
            applied.Value.Variation.ProjectId,
            applied.Value.Adjustment.Id,
            "AppliedToBaseline",
            MoneyAmountDto.Lkr(applied.Value.PreviousContractValueMinorUnits),
            MoneyAmountDto.Lkr(applied.Value.NewContractValueMinorUnits),
            applied.Value.Variation.RowVersion));
    }

    private static async Task<IResult> ListContractAdjustments(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may list contract adjustments.");

        var workspace = services.GetService<IVariationWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var items = await workspace.ListAdjustmentsAsync(projectId, cancellationToken);
        var payload = items.Select(a => new ContractAdjustmentDto(
            a.Id,
            a.ProjectId,
            a.AgreementId,
            a.SourceType.ToString(),
            a.SourceId,
            a.AmountMinorUnits,
            a.PostedByUserId,
            a.ApprovedByOwnerUserId,
            a.PostedAt)).ToList();
        return Results.Ok(payload);
    }

    private static Guid ParseAgreementGuid(string id)
    {
        var trimmed = id.Trim();
        if (Guid.TryParse(trimmed, out var direct))
            return direct;

        var underscoreIndex = trimmed.IndexOf('_');
        if (underscoreIndex > 0 && underscoreIndex < trimmed.Length - 1)
        {
            if (Guid.TryParse(trimmed[(underscoreIndex + 1)..], out var prefixed))
                return prefixed;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
        Span<byte> bytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(bytes);
        return new Guid(bytes);
    }
}
