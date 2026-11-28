using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.HandoverReviews;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-9 handover HTTP: draft assemble → publish (upload ≠ publish) → Owner return/accept.
/// </summary>
public static class ActiveProjectHandoverEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectHandoverEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet("/v1/projects/{projectId:guid}/handover", ListHandovers)
            .WithName("ListHandoverPackages")
            .WithTags("ActiveProject-Shared")
            .WithSummary("List handover packages; Owner sees published only (no ObjectKeys).");

        app.MapGet(
                "/v1/projects/{projectId:guid}/handover/{handoverId:guid}",
                GetHandover)
            .WithName("GetHandoverPackage")
            .WithTags("ActiveProject-Shared")
            .WithSummary("Get one handover package; Owner sees published only (no ObjectKeys).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover",
                CreateHandoverDraft)
            .WithName("CreateHandoverDraft")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM creates a Draft handover package with default checklist.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/checklist/complete",
                CompleteChecklistItem)
            .WithName("CompleteHandoverChecklistItem")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM marks a required checklist item complete.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/documents",
                AttachDocument)
            .WithName("AttachHandoverDocument")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM attaches a private package document (does not publish).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/publish",
                PublishHandover)
            .WithName("PublishHandover")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM publishes assembled package to Owner (upload alone is insufficient).");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/handover/return",
                ReturnHandover)
            .WithName("ReturnHandover")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner returns the current SubmittedToOwner package (reason required).");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/handover/accept",
                AcceptHandover)
            .WithName("AcceptHandover")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner acknowledges/accepts the current SubmittedToOwner package.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/handover/{handoverId:guid}/respond",
                RespondHandover)
            .WithName("RespondHandover")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner accept or return of a published handover (return reason mandatory on Return).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/handover/{handoverId:guid}/open-correction",
                OpenCorrectionRevision)
            .WithName("OpenHandoverCorrectionRevision")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM opens a new Draft correction revision after Owner return (prior package retained).");

        return app;
    }

    private static async Task<IResult> ListHandovers(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedHandoverProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return Unavailable();

        var packages = await workspace.ListAsync(projectId, gate.Actor!, cancellationToken);

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            var published = packages
                .Select(p => ownerPolicy.Project(gate.Actor, p))
                .Where(dto => dto is not null)
                .Select(dto => dto!)
                .ToList();
            return Results.Ok(published);
        }

        var summaries = packages.Select(p => new HandoverPackageSummaryDto(
            p.Id,
            p.ProjectId,
            p.Status.ToString(),
            p.PackageVersion,
            PublishedToOwner: p.SubmittedAt is not null &&
                              p.Status is not (HandoverStatus.Draft or HandoverStatus.ReturnedForRectification)))
            .ToList();
        return Results.Ok(summaries);
    }

    private static async Task<IResult> GetHandover(
        Guid projectId,
        Guid handoverId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedHandoverProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return Unavailable();

        var package = await workspace.GetAsync(projectId, handoverId, gate.Actor!, cancellationToken);
        if (package is null)
            return Results.NotFound();

        if (gate.Actor!.Role == ActorRole.ProjectOwner)
        {
            var dto = ownerPolicy.Project(gate.Actor, package);
            return dto is null ? Results.NotFound() : Results.Ok(dto);
        }

        return Results.Ok(ToSummary(package));
    }

    private static async Task<IResult> CreateHandoverDraft(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may create handover drafts.");

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return Unavailable();

        var created = HandoverService.CreateDraft(gate.Actor, projectId, DateTimeOffset.UtcNow);
        if (!created.IsSuccess)
            return HndFailure(created.Error!);

        workspace.Save(created.Value!);
        return Results.Ok(ToSummary(created.Value!));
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
        var ctx = await ResolvePmPackage(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null || string.IsNullOrWhiteSpace(request.ChecklistCode))
            return BadRequest("checklistCode is required.");

        var updated = HandoverService.CompleteChecklistItem(
            ctx.Actor!, ctx.Package!, request.ChecklistCode, DateTimeOffset.UtcNow);
        if (!updated.IsSuccess)
            return HndFailure(updated.Error!);

        ctx.Workspace!.Save(updated.Value!);
        return Results.Ok(ToSummary(updated.Value!));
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
        var ctx = await ResolvePmPackage(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return BadRequest("Request body is required.");

        var attached = HandoverService.AttachPrivateDocument(
            ctx.Actor!,
            ctx.Package!,
            request.DocumentRole,
            request.ObjectKey,
            request.MimeType,
            request.SizeBytes);
        if (!attached.IsSuccess)
            return HndFailure(attached.Error!);

        ctx.Workspace!.Save(attached.Value!);
        // Never return ObjectKey to clients on summary.
        return Results.Ok(ToSummary(attached.Value!));
    }

    private static async Task<IResult> PublishHandover(
        Guid projectId,
        Guid handoverId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolvePmPackage(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var published = HandoverService.PublishToOwner(
            ctx.Actor!, ctx.Package!, DateTimeOffset.UtcNow);
        if (!published.IsSuccess)
            return HndFailure(published.Error!);

        ctx.Workspace!.Save(published.Value!.Package);
        return Results.Ok(ToSummary(published.Value.Package));
    }

    private static async Task<IResult> ReturnHandover(
        Guid projectId,
        HandoverReturnRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveOwnerSubmitted(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        if (request is null)
            return BadRequest("returnReason is required.");

        var returned = HandoverService.OwnerReturn(
            ctx.Actor!, ctx.Package!, request.ReturnReason, DateTimeOffset.UtcNow);
        if (!returned.IsSuccess)
            return HndFailure(returned.Error!);

        ctx.Workspace!.Save(returned.Value!.Package);
        return Results.Ok(ToSummary(returned.Value.Package));
    }

    private static async Task<IResult> AcceptHandover(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedHandoverProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolveOwnerSubmitted(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var accepted = HandoverService.OwnerAcknowledge(
            ctx.Actor!, ctx.Package!, DateTimeOffset.UtcNow);
        if (!accepted.IsSuccess)
            return HndFailure(accepted.Error!);

        ctx.Workspace!.Save(accepted.Value!.Package);
        return Results.Ok(ownerPolicy.Project(ctx.Actor!, accepted.Value.Package));
    }

    private static async Task<IResult> RespondHandover(
        Guid projectId,
        Guid handoverId,
        HandoverRespondRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerPublishedHandoverProjectionPolicy ownerPolicy,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may respond to handover.");

        if (request is null || string.IsNullOrWhiteSpace(request.Decision))
            return BadRequest("decision is required (Accept or Return).");

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return Unavailable();

        var package = await workspace.GetAsync(projectId, handoverId, gate.Actor, cancellationToken);
        if (package is null)
            return Results.NotFound();

        if (package.Status != HandoverStatus.SubmittedToOwner)
            return Results.NotFound();

        var decision = request.Decision.Trim();
        if (decision.Equals("Accept", StringComparison.OrdinalIgnoreCase) ||
            decision.Equals("Acknowledge", StringComparison.OrdinalIgnoreCase))
        {
            var accepted = HandoverService.OwnerAcknowledge(
                gate.Actor, package, DateTimeOffset.UtcNow);
            if (!accepted.IsSuccess)
                return HndFailure(accepted.Error!);

            workspace.Save(accepted.Value!.Package);
            return Results.Ok(ownerPolicy.Project(gate.Actor, accepted.Value.Package));
        }

        if (decision.Equals("Return", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(request.ReturnReason))
                return BadRequest("returnReason is required when decision is Return.");

            var returned = HandoverService.OwnerReturn(
                gate.Actor, package, request.ReturnReason, DateTimeOffset.UtcNow);
            if (!returned.IsSuccess)
                return HndFailure(returned.Error!);

            workspace.Save(returned.Value!.Package);
            return Results.Ok(ToSummary(returned.Value.Package));
        }

        return BadRequest("decision must be Accept or Return.");
    }

    private static async Task<IResult> OpenCorrectionRevision(
        Guid projectId,
        Guid handoverId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var ctx = await ResolvePmPackage(
            httpContext, actorFactory, services, projectId, handoverId, cancellationToken);
        if (ctx.Error is not null)
            return ctx.Error;

        var opened = HandoverService.OpenCorrectionRevision(
            ctx.Actor!, ctx.Package!, DateTimeOffset.UtcNow);
        if (!opened.IsSuccess)
            return HndFailure(opened.Error!);

        ctx.Workspace!.Save(opened.Value!);
        return Results.Ok(ToSummary(opened.Value!));
    }

    private static HandoverPackageSummaryDto ToSummary(DigitalHandover package) =>
        new(
            package.Id,
            package.ProjectId,
            package.Status.ToString(),
            package.PackageVersion,
            PublishedToOwner: package.SubmittedAt is not null &&
                              package.Status is not (HandoverStatus.Draft or HandoverStatus.ReturnedForRectification));

    private static async Task<(
        ActorContext? Actor,
        DigitalHandover? Package,
        IHandoverWorkspace? Workspace,
        IResult? Error)> ResolvePmPackage(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        Guid handoverId,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return (null, null, null, Forbidden("Only the Contractor PM may mutate handover drafts."));

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var package = await workspace.GetAsync(projectId, handoverId, gate.Actor, cancellationToken);
        if (package is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, package, workspace, null);
    }

    private static async Task<(
        ActorContext? Actor,
        DigitalHandover? Package,
        IHandoverWorkspace? Workspace,
        IResult? Error)> ResolveOwnerSubmitted(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return (null, null, null, gate.Error);

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return (null, null, null, Forbidden("Only the Project Owner may accept/return handover."));

        var workspace = services.GetService<IHandoverWorkspace>();
        if (workspace is null)
            return (null, null, null, Unavailable());

        var packages = await workspace.ListAsync(projectId, gate.Actor, cancellationToken);
        var submitted = packages
            .Where(p => p.Status == HandoverStatus.SubmittedToOwner)
            .OrderByDescending(p => p.SubmittedAt)
            .FirstOrDefault();

        if (submitted is null)
            return (null, null, null, Results.NotFound());

        return (gate.Actor, submitted, workspace, null);
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveAssigned(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return (null, Results.NotFound());

        return (gate.Actor, null);
    }

    private static IResult HndFailure(HandoverError error)
    {
        var status = error.Code switch
        {
            HandoverErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            HandoverErrorCode.PrivateDocumentDenied => StatusCodes.Status403Forbidden,
            HandoverErrorCode.InvalidState => StatusCodes.Status409Conflict,
            HandoverErrorCode.UploadNotPublish => StatusCodes.Status409Conflict,
            HandoverErrorCode.ChecklistIncomplete => StatusCodes.Status409Conflict,
            HandoverErrorCode.FinalRevisionImmutable => StatusCodes.Status409Conflict,
            HandoverErrorCode.PrematureComplete => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Handover mutation rejected",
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
