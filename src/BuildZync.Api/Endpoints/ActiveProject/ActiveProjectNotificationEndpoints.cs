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
            .WithTags("ActiveProject")
            .WithSummary("PM lists project notification outbox entries (idempotent delivery keys).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/notification-outbox/{entryId:guid}/retry",
                RetryOutbox)
            .WithName("RetryNotificationOutbox")
            .WithTags("ActiveProject")
            .WithSummary("Retry or acknowledge an outbox entry; Sent/Delivered retries are no-ops.");

        return app;
    }

    private static async Task<IResult> ListOutbox(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = SyntheticActorEndpointGate.ResolveActorAndProjectClient(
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
        var gate = SyntheticActorEndpointGate.ResolveActorAndProjectClient(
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
