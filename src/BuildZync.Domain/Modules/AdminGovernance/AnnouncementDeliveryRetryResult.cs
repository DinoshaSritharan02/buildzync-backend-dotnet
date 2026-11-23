namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed record AnnouncementDeliveryRetryResult(
    AnnouncementDeliveryAttempt Attempt,
    PlatformAnnouncement Announcement,
    AdminAuditEvent? AuditEvent,
    bool WasAlreadyTerminal);
