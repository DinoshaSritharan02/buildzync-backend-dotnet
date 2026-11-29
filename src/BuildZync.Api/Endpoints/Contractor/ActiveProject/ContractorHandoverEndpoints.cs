using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project digital handover draft, checklist, attachment, publish, and correction endpoints.
/// </summary>
public static class ContractorHandoverEndpoints
{
    public static IEndpointRouteBuilder MapContractorHandoverEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover",
                CreateHandoverDraft)
            .WithName("CreateHandoverDraft")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM creates a Draft handover package with default checklist.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/checklist/complete",
                CompleteChecklistItem)
            .WithName("CompleteHandoverChecklistItem")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM marks a required checklist item complete.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents",
                AttachDocument)
            .WithName("AttachHandoverDocument")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM attaches a private package document (does not publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/publish",
                PublishHandover)
            .WithName("PublishHandover")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM publishes assembled package to Owner (upload alone is insufficient).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/open-correction",
                OpenCorrectionRevision)
            .WithName("OpenHandoverCorrectionRevision")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM opens a new Draft correction revision after Owner return (prior package retained).");

        return app;
    }

    private static async Task<IResult> CreateHandoverDraft(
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
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may create handover drafts.");

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var created = HandoverService.CreateDraft(gate.Actor, projectId, DateTimeOffset.UtcNow);
        if (!created.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(created.Error!);

        workspace.Save(created.Value!);
        return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(created.Value!));
    }

    private static async Task<IResult> CompleteChecklistItem(
        Guid projectId,
        Guid handoverId,
        HandoverChecklistCompleteRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectHandoverSharedEndpoints.ResolvePmPackageAsync(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.ChecklistCode))
            return ActiveProjectHttpHelpers.BadRequest("checklistCode is required.");

        var updated = HandoverService.CompleteChecklistItem(
            ctx.Actor!, ctx.Package!, request.ChecklistCode, DateTimeOffset.UtcNow);
        if (!updated.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(updated.Error!);

        ctx.Workspace!.Save(updated.Value!);
        return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(updated.Value!));
    }

    private static async Task<IResult> AttachDocument(
        Guid projectId,
        Guid handoverId,
        HandoverAttachDocumentRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectHandoverSharedEndpoints.ResolvePmPackageAsync(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        var attached = HandoverService.AttachPrivateDocument(
            ctx.Actor!,
            ctx.Package!,
            request.DocumentRole,
            request.ObjectKey,
            request.MimeType,
            request.SizeBytes,
            request.FileAssetId);
        if (!attached.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(attached.Error!);

        ctx.Workspace!.Save(attached.Value!);
        return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(attached.Value!));
    }

    private static async Task<IResult> PublishHandover(
        Guid projectId,
        Guid handoverId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectHandoverSharedEndpoints.ResolvePmPackageAsync(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var published = HandoverService.PublishToOwner(
            ctx.Actor!, ctx.Package!, DateTimeOffset.UtcNow);
        if (!published.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(published.Error!);

        ctx.Workspace!.Save(published.Value!.Package);
        return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(published.Value.Package));
    }

    private static async Task<IResult> OpenCorrectionRevision(
        Guid projectId,
        Guid handoverId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ActiveProjectHandoverSharedEndpoints.ResolvePmPackageAsync(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var opened = HandoverService.OpenCorrectionRevision(
            ctx.Actor!, ctx.Package!, DateTimeOffset.UtcNow);
        if (!opened.IsSuccess)
            return ActiveProjectHandoverSharedEndpoints.HndFailure(opened.Error!);

        ctx.Workspace!.Save(opened.Value!);
        return Results.Ok(ActiveProjectHandoverSharedEndpoints.ToSummary(opened.Value!));
    }
}
