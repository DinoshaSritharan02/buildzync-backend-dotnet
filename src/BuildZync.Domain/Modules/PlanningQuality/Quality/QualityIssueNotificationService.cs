using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>
/// M6-15 quality-issue notification intents via existing M6-16 outbox.
/// Does not invent a second queue; fan-out only for eligible committed transitions.
/// </summary>
public static class QualityIssueNotificationService
{
    /// <summary>
    /// Transitions that warrant membership-scoped notifications.
    /// Rectified alone is not eligible — upload/rectify ≠ published for Owner inspection.
    /// </summary>
    public static bool IsNotificationEligible(TaskDefectEventType eventType) =>
        eventType is TaskDefectEventType.Flagged
            or TaskDefectEventType.Assigned
            or TaskDefectEventType.Republished
            or TaskDefectEventType.Reopened
            or TaskDefectEventType.Resolved;

    /// <summary>
    /// Enqueue outbox entries for authorised same-project recipients only.
    /// Idempotency reuses <see cref="NotificationOutboxService"/> keys (event id + recipient + channel).
    /// </summary>
    public static QualityResult<IReadOnlyList<NotificationOutboxEntry>> EnqueueForIssueEvent(
        TaskDefectEvent defectEvent,
        IReadOnlyList<(Guid UserId, Guid ProjectId)> projectMembers,
        IReadOnlyList<NotificationOutboxEntry> existing,
        DateTimeOffset queuedAt,
        NotificationChannel channel = NotificationChannel.InApp)
    {
        if (!IsNotificationEligible(defectEvent.EventType))
        {
            return QualityResult<IReadOnlyList<NotificationOutboxEntry>>.Fail(
                QualityErrorCode.NotificationNotEligible,
                $"Defect event '{defectEvent.EventType}' does not emit notifications until a publish/inspect transition.");
        }

        var recipients = projectMembers
            .Where(m => m.ProjectId == defectEvent.ProjectId)
            .Select(m => m.UserId)
            .Where(id => id != defectEvent.ActorUserId)
            .Distinct()
            .ToList();

        // Correlation: task id as thread, defect event id as message — no private payloads.
        var threadCorrelationId = defectEvent.TaskId;
        var messageCorrelationId = defectEvent.Id;
        var created = new List<NotificationOutboxEntry>();
        var working = existing.ToList();

        foreach (var recipientId in recipients)
        {
            var enqueue = NotificationOutboxService.Enqueue(
                defectEvent.ProjectId,
                threadCorrelationId,
                messageCorrelationId,
                recipientId,
                channel,
                queuedAt,
                working);

            if (!enqueue.IsSuccess)
            {
                if (enqueue.Error!.Code == CommunicationsErrorCode.DuplicateOutbox)
                    continue;

                return QualityResult<IReadOnlyList<NotificationOutboxEntry>>.Fail(
                    enqueue.Error.Code,
                    enqueue.Error.Message);
            }

            created.Add(enqueue.Value!);
            working.Add(enqueue.Value!);
        }

        return QualityResult<IReadOnlyList<NotificationOutboxEntry>>.Ok(created);
    }

    /// <summary>
    /// Safe audit projection for notification intent — excludes object keys and commercial fields.
    /// </summary>
    public static QualityIssueNotificationIntent ToSafeIntent(
        TaskDefectEvent defectEvent,
        Guid recipientUserId,
        NotificationChannel channel)
    {
        var key = $"{defectEvent.Id:N}:{recipientUserId:N}:{channel}";
        return new QualityIssueNotificationIntent(
            defectEvent.Id,
            defectEvent.TaskId,
            defectEvent.ProjectId,
            defectEvent.EventType.ToString(),
            defectEvent.ActorUserId,
            recipientUserId,
            channel.ToString(),
            key);
    }
}

/// <summary>Private-payload-safe notification intent for quality issue events (M6-15).</summary>
public sealed record QualityIssueNotificationIntent(
    Guid DefectEventId,
    Guid TaskId,
    Guid ProjectId,
    string EventType,
    Guid ActorUserId,
    Guid RecipientUserId,
    string Channel,
    string IdempotencyKey);
