using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// M7-05 platform announcement publishing, configuration/moderation and delivery retries.
/// Audience/payload version immutable after publish; retries are idempotent (no double-broadcast).
/// </summary>
public static class AdminAnnouncementService
{
    private static readonly AnnouncementDeliveryChannel[] DefaultPublishChannels =
    [
        AnnouncementDeliveryChannel.InApp,
        AnnouncementDeliveryChannel.Email
    ];

    public static AdminGovernanceResult<PlatformAnnouncement> CreateDraft(
        ActorContext actor,
        string title,
        string body,
        AnnouncementAudienceScope audience,
        DateTimeOffset createdAt,
        Guid? announcementId = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailAnnouncement(gate.Error!);

        var validation = ValidatePayload(title, body);
        if (!validation.IsSuccess)
            return FailAnnouncement(validation.Error!);

        return AdminGovernanceResult<PlatformAnnouncement>.Ok(
            new PlatformAnnouncement(
                announcementId ?? Guid.NewGuid(),
                title.Trim(),
                body.Trim(),
                audience,
                AnnouncementStatus.Draft,
                PayloadVersion: 1,
                IsPayloadImmutable: false,
                actor.UserId,
                createdAt,
                ValidatedByUserId: null,
                ValidatedAt: null,
                PublishedByUserId: null,
                PublishedAt: null,
                ModeratedByUserId: null,
                ModeratedAt: null,
                ModerationReason: null));
    }

    /// <summary>Configure draft title/body/audience before validation/publish.</summary>
    public static AdminGovernanceResult<(PlatformAnnouncement Announcement, AdminAuditEvent Audit)> ConfigureDraft(
        ActorContext actor,
        PlatformAnnouncement announcement,
        string? title,
        string? body,
        AnnouncementAudienceScope? audience,
        DateTimeOffset configuredAt,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailConfigure(gate.Error!);

        if (announcement.IsPayloadImmutable ||
            announcement.Status is not (AnnouncementStatus.Draft or AnnouncementStatus.Validated))
        {
            return AdminGovernanceResult<(PlatformAnnouncement, AdminAuditEvent)>.Fail(
                AdminGovernanceErrorCode.PayloadImmutable,
                "Audience/payload cannot change after publication.");
        }

        var nextTitle = title is null ? announcement.Title : title.Trim();
        var nextBody = body is null ? announcement.Body : body.Trim();
        var nextAudience = audience ?? announcement.Audience;

        var validation = ValidatePayload(nextTitle, nextBody);
        if (!validation.IsSuccess)
            return FailConfigure(validation.Error!);

        var bumped = announcement.Title != nextTitle
            || announcement.Body != nextBody
            || announcement.Audience != nextAudience;

        var updated = announcement with
        {
            Title = nextTitle,
            Body = nextBody,
            Audience = nextAudience,
            Status = AnnouncementStatus.Draft,
            PayloadVersion = bumped ? announcement.PayloadVersion + 1 : announcement.PayloadVersion,
            ValidatedByUserId = null,
            ValidatedAt = null
        };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.AnnouncementConfigure,
            "CONFIGURE",
            actor.UserId,
            updated.Id,
            updated.PayloadVersion,
            $"Configured announcement '{updated.Id}' payload v{updated.PayloadVersion}.",
            configuredAt);

        return AdminGovernanceResult<(PlatformAnnouncement, AdminAuditEvent)>.Ok((updated, audit));
    }

    public static AdminGovernanceResult<(PlatformAnnouncement Announcement, AdminAuditEvent Audit)> Validate(
        ActorContext actor,
        PlatformAnnouncement announcement,
        DateTimeOffset validatedAt,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailConfigure(gate.Error!);

        if (announcement.Status != AnnouncementStatus.Draft)
        {
            return AdminGovernanceResult<(PlatformAnnouncement, AdminAuditEvent)>.Fail(
                AdminGovernanceErrorCode.InvalidState,
                $"Cannot validate from status {announcement.Status}.");
        }

        var updated = announcement with
        {
            Status = AnnouncementStatus.Validated,
            ValidatedByUserId = actor.UserId,
            ValidatedAt = validatedAt
        };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.AnnouncementValidate,
            "VALIDATE",
            actor.UserId,
            updated.Id,
            updated.PayloadVersion,
            $"Validated announcement '{updated.Id}' payload v{updated.PayloadVersion}.",
            validatedAt);

        return AdminGovernanceResult<(PlatformAnnouncement, AdminAuditEvent)>.Ok((updated, audit));
    }

    public static AdminGovernanceResult<AnnouncementPublishResult> Publish(
        ActorContext actor,
        PlatformAnnouncement announcement,
        DateTimeOffset publishedAt,
        IReadOnlyList<AnnouncementDeliveryAttempt> existingAttempts,
        IReadOnlyList<AnnouncementDeliveryChannel>? channels = null,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailPublish(gate.Error!);

        if (announcement.Status is not (AnnouncementStatus.Draft or AnnouncementStatus.Validated))
        {
            return AdminGovernanceResult<AnnouncementPublishResult>.Fail(
                AdminGovernanceErrorCode.InvalidState,
                $"Cannot publish from status {announcement.Status}.");
        }

        var publishChannels = channels is { Count: > 0 } ? channels : DefaultPublishChannels;
        var attempts = new List<AnnouncementDeliveryAttempt>();

        foreach (var channel in publishChannels)
        {
            var key = BuildDeliveryKey(announcement.Id, announcement.PayloadVersion, channel);
            if (existingAttempts.Any(a =>
                    string.Equals(a.IdempotencyKey, key, StringComparison.Ordinal)))
            {
                return AdminGovernanceResult<AnnouncementPublishResult>.Fail(
                    AdminGovernanceErrorCode.DuplicateDelivery,
                    $"Delivery already queued for idempotency key '{key}'.");
            }

            attempts.Add(new AnnouncementDeliveryAttempt(
                Guid.NewGuid(),
                announcement.Id,
                announcement.PayloadVersion,
                channel,
                key,
                AnnouncementDeliveryStatus.Queued,
                AttemptNo: 0,
                LastErrorCode: null,
                publishedAt,
                LastAttemptedAt: null,
                NextRetryAt: null));
        }

        var published = announcement with
        {
            Status = AnnouncementStatus.DeliveryQueued,
            IsPayloadImmutable = true,
            PublishedByUserId = actor.UserId,
            PublishedAt = publishedAt
        };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.AnnouncementPublish,
            "PUBLISH",
            actor.UserId,
            published.Id,
            published.PayloadVersion,
            $"Published announcement '{published.Id}' payload v{published.PayloadVersion} to {attempts.Count} channel(s).",
            publishedAt);

        return AdminGovernanceResult<AnnouncementPublishResult>.Ok(
            new AnnouncementPublishResult(published, attempts, audit));
    }

    public static AdminGovernanceResult<AnnouncementModerateResult> ModerateWithdraw(
        ActorContext actor,
        PlatformAnnouncement announcement,
        string reason,
        DateTimeOffset moderatedAt,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailModerate(gate.Error!);

        if (string.IsNullOrWhiteSpace(reason))
        {
            return AdminGovernanceResult<AnnouncementModerateResult>.Fail(
                AdminGovernanceErrorCode.ModerationReasonRequired,
                "moderation reason is required.");
        }

        if (announcement.Status is AnnouncementStatus.Draft or AnnouncementStatus.Withdrawn)
        {
            return AdminGovernanceResult<AnnouncementModerateResult>.Fail(
                AdminGovernanceErrorCode.InvalidState,
                $"Cannot moderate from status {announcement.Status}.");
        }

        // Withdraw freezes/leaves payload; never rewrites published title/body/audience.
        var withdrawn = announcement with
        {
            Status = AnnouncementStatus.Withdrawn,
            IsPayloadImmutable = true,
            ModeratedByUserId = actor.UserId,
            ModeratedAt = moderatedAt,
            ModerationReason = reason.Trim()
        };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.AnnouncementModerate,
            "WITHDRAW",
            actor.UserId,
            withdrawn.Id,
            withdrawn.PayloadVersion,
            $"Withdrew announcement '{withdrawn.Id}' payload v{withdrawn.PayloadVersion}: {withdrawn.ModerationReason}",
            moderatedAt);

        return AdminGovernanceResult<AnnouncementModerateResult>.Ok(
            new AnnouncementModerateResult(withdrawn, audit));
    }

    /// <summary>
    /// Authorised delivery retry. Already Delivered/Sent returns the same attempt (no second broadcast).
    /// </summary>
    public static AdminGovernanceResult<AnnouncementDeliveryRetryResult> RetryDelivery(
        ActorContext actor,
        PlatformAnnouncement announcement,
        AnnouncementDeliveryAttempt attempt,
        bool deliverySucceeded,
        DateTimeOffset attemptedAt,
        string? errorCode = null,
        TimeSpan? retryDelay = null,
        Guid? auditId = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailRetry(gate.Error!);

        if (attempt.AnnouncementId != announcement.Id ||
            attempt.PayloadVersion != announcement.PayloadVersion)
        {
            return AdminGovernanceResult<AnnouncementDeliveryRetryResult>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "Retry must target the exact published announcement payload version.");
        }

        if (announcement.Status == AnnouncementStatus.Withdrawn)
        {
            return AdminGovernanceResult<AnnouncementDeliveryRetryResult>.Fail(
                AdminGovernanceErrorCode.InvalidState,
                "Cannot retry delivery for a withdrawn announcement.");
        }

        if (attempt.Status is AnnouncementDeliveryStatus.Sent or AnnouncementDeliveryStatus.Delivered)
        {
            return AdminGovernanceResult<AnnouncementDeliveryRetryResult>.Ok(
                new AnnouncementDeliveryRetryResult(attempt, announcement, AuditEvent: null, WasAlreadyTerminal: true));
        }

        AnnouncementDeliveryAttempt nextAttempt;
        if (deliverySucceeded)
        {
            nextAttempt = attempt with
            {
                Status = AnnouncementDeliveryStatus.Delivered,
                AttemptNo = attempt.AttemptNo + 1,
                LastErrorCode = null,
                LastAttemptedAt = attemptedAt,
                NextRetryAt = null
            };
        }
        else
        {
            nextAttempt = attempt with
            {
                Status = AnnouncementDeliveryStatus.Retrying,
                AttemptNo = attempt.AttemptNo + 1,
                LastErrorCode = errorCode ?? "DELIVERY_FAILED",
                LastAttemptedAt = attemptedAt,
                NextRetryAt = attemptedAt.Add(retryDelay ?? TimeSpan.FromMinutes(1))
            };
        }

        var nextAnnouncementStatus = deliverySucceeded
            ? AnnouncementStatus.Delivered
            : AnnouncementStatus.PartialFailure;

        // Preserve DeliveryQueued/PartialFailure semantics when sibling channels still pending —
        // caller supplies aggregate status via MarkDeliveryAggregate when needed.
        var updatedAnnouncement = announcement with { Status = nextAnnouncementStatus };

        var audit = NewAudit(
            auditId,
            AdminAuditCategory.AnnouncementDeliveryRetry,
            deliverySucceeded ? "RETRY_SUCCESS" : "RETRY_FAILED",
            actor.UserId,
            announcement.Id,
            announcement.PayloadVersion,
            deliverySucceeded
                ? $"Delivery succeeded for '{attempt.IdempotencyKey}' attempt #{nextAttempt.AttemptNo}."
                : $"Delivery retry failed for '{attempt.IdempotencyKey}' attempt #{nextAttempt.AttemptNo}.",
            attemptedAt);

        return AdminGovernanceResult<AnnouncementDeliveryRetryResult>.Ok(
            new AnnouncementDeliveryRetryResult(nextAttempt, updatedAnnouncement, audit, WasAlreadyTerminal: false));
    }

    public static AdminGovernanceResult<PlatformAnnouncement> MarkDeliveryAggregate(
        ActorContext actor,
        PlatformAnnouncement announcement,
        IReadOnlyList<AnnouncementDeliveryAttempt> attempts)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailAnnouncement(gate.Error!);

        if (announcement.Status == AnnouncementStatus.Withdrawn)
            return AdminGovernanceResult<PlatformAnnouncement>.Ok(announcement);

        var relevant = attempts
            .Where(a => a.AnnouncementId == announcement.Id && a.PayloadVersion == announcement.PayloadVersion)
            .ToList();

        if (relevant.Count == 0)
            return AdminGovernanceResult<PlatformAnnouncement>.Ok(announcement);

        var allDelivered = relevant.All(a =>
            a.Status is AnnouncementDeliveryStatus.Delivered or AnnouncementDeliveryStatus.Sent);
        var anyFailed = relevant.Any(a =>
            a.Status is AnnouncementDeliveryStatus.Failed or AnnouncementDeliveryStatus.Retrying);

        var status = allDelivered
            ? AnnouncementStatus.Delivered
            : anyFailed
                ? AnnouncementStatus.PartialFailure
                : AnnouncementStatus.DeliveryQueued;

        return AdminGovernanceResult<PlatformAnnouncement>.Ok(announcement with { Status = status });
    }

    public static string BuildDeliveryKey(
        Guid announcementId,
        int payloadVersion,
        AnnouncementDeliveryChannel channel) =>
        $"{announcementId:N}:v{payloadVersion}:{channel}";

    private static AdminGovernanceResult<object> ValidatePayload(string title, string body)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "title is required.");
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "body is required.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    private static AdminGovernanceResult<object> EnsureAdminWithMfa(ActorContext actor)
    {
        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot manage platform announcements.");
        }

        if (!actor.MfaVerified)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.MfaRequired,
                "Platform Admin MFA is required for announcement operations.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    private static AdminAuditEvent NewAudit(
        Guid? auditId,
        AdminAuditCategory category,
        string action,
        Guid actorUserId,
        Guid? subjectId,
        int? subjectVersion,
        string summary,
        DateTimeOffset occurredAt) =>
        new(
            auditId ?? Guid.NewGuid(),
            category,
            action,
            actorUserId,
            subjectId,
            subjectVersion,
            summary,
            occurredAt);

    private static AdminGovernanceResult<PlatformAnnouncement> FailAnnouncement(AdminGovernanceError error) =>
        AdminGovernanceResult<PlatformAnnouncement>.Fail(error.Code, error.Message);

    private static AdminGovernanceResult<(PlatformAnnouncement, AdminAuditEvent)> FailConfigure(
        AdminGovernanceError error) =>
        AdminGovernanceResult<(PlatformAnnouncement, AdminAuditEvent)>.Fail(error.Code, error.Message);

    private static AdminGovernanceResult<AnnouncementPublishResult> FailPublish(AdminGovernanceError error) =>
        AdminGovernanceResult<AnnouncementPublishResult>.Fail(error.Code, error.Message);

    private static AdminGovernanceResult<AnnouncementModerateResult> FailModerate(AdminGovernanceError error) =>
        AdminGovernanceResult<AnnouncementModerateResult>.Fail(error.Code, error.Message);

    private static AdminGovernanceResult<AnnouncementDeliveryRetryResult> FailRetry(AdminGovernanceError error) =>
        AdminGovernanceResult<AnnouncementDeliveryRetryResult>.Fail(error.Code, error.Message);
}
