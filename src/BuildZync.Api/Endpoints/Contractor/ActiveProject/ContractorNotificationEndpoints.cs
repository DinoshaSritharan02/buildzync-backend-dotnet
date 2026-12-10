using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-13 notification outbox HTTP (M6-16): list + idempotent retry/acknowledge.
/// </summary>
public static class ActiveProjectNotificationEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectNotificationEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/notification-outbox",
                ListOutbox)
            .WithName("ListNotificationOutbox")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists project notification outbox entries (idempotent delivery keys).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/notification-outbox",
                EnqueueOutbox)
            .WithName("EnqueueNotificationOutbox")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM enqueues a notification outbox entry; duplicate idempotency key → 409.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/notification-outbox/{entryId:guid}",
                GetOutbox)
            .WithName("GetNotificationOutboxEntry")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM reads one notification outbox entry.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/notification-outbox/{entryId:guid}/retry",
                RetryOutbox)
            .WithName("RetryNotificationOutbox")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("Retry or acknowledge an outbox entry; Sent/Delivered retries are no-ops.");

        return app;
    }

    private static async Task<IResult> EnqueueOutbox(
        Guid projectId,
        NotificationOutboxEnqueueRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may enqueue notification outbox.");

        if (request is null ||
            request.ThreadId == Guid.Empty ||
            request.MessageId == Guid.Empty ||
            request.RecipientUserId == Guid.Empty ||
            string.IsNullOrWhiteSpace(request.Channel))
        {
            return BadRequest("threadId, messageId, recipientUserId, and channel are required.");
        }

        if (!Enum.TryParse<NotificationChannel>(request.Channel, ignoreCase: true, out var channel))
            return BadRequest($"Unknown channel '{request.Channel}'.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var existing = await workspace.ListOutboxAsync(projectId, cancellationToken);
        var enqueued = NotificationOutboxService.Enqueue(
            projectId,
            request.ThreadId,
            request.MessageId,
            request.RecipientUserId,
            channel,
            DateTimeOffset.UtcNow,
            existing);

        if (!enqueued.IsSuccess)
            return OutboxFailure(enqueued.Error!);

        workspace.SaveOutboxEntry(enqueued.Value!);
        return Results.Ok(ToDto(enqueued.Value!));
    }

    private static async Task<IResult> GetOutbox(
        Guid projectId,
        Guid entryId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may load notification outbox entries.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var entry = await workspace.GetOutboxEntryAsync(entryId, cancellationToken);
        if (entry is null || entry.ProjectId != projectId)
            return Results.NotFound();

        return Results.Ok(ToDto(entry));
    }

    private static async Task<IResult> ListOutbox(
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

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list notification outbox.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var entries = await workspace.ListOutboxAsync(projectId, cancellationToken);
        return Results.Ok(entries.Select(ToDto).ToList());
    }

    private static async Task<IResult> RetryOutbox(
        Guid projectId,
        Guid entryId,
        NotificationOutboxRetryRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may retry notification outbox.");

        if (request is null)
            return BadRequest("deliverySucceeded is required.");

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor, cancellationToken);
        if (snapshot is null)
            return Results.NotFound();

        var workspace = services.GetService<IChatWorkspace>();
        if (workspace is null)
            return Unavailable();

        var entry = await workspace.GetOutboxEntryAsync(entryId, cancellationToken);
        if (entry is null || entry.ProjectId != projectId)
            return Results.NotFound();

        var retried = NotificationOutboxService.RetryOrAcknowledge(
            entry,
            request.DeliverySucceeded,
            DateTimeOffset.UtcNow,
            request.ErrorCode);

        if (!retried.IsSuccess)
            return OutboxFailure(retried.Error!);

        workspace.SaveOutboxEntry(retried.Value!);
        return Results.Ok(ToDto(retried.Value!));
    }

    private static NotificationOutboxEntryDto ToDto(NotificationOutboxEntry e) =>
        new(
            e.Id,
            e.ProjectId,
            e.ThreadId,
            e.MessageId,
            e.RecipientUserId,
            e.Channel.ToString(),
            e.Status.ToString(),
            e.AttemptNo,
            e.LastErrorCode,
            e.QueuedAt,
            e.NextRetryAt);

    private static IResult OutboxFailure(CommunicationsError error) =>
        Results.Json(
            new
            {
                title = "Notification outbox rejected",
                status = StatusCodes.Status409Conflict,
                code = error.Code,
                detail = error.Message
            },
            statusCode: StatusCodes.Status409Conflict);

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
