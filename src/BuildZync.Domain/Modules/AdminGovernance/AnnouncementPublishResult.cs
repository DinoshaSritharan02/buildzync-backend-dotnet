namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed record AnnouncementPublishResult(
    PlatformAnnouncement Announcement,
    IReadOnlyList<AnnouncementDeliveryAttempt> DeliveryAttempts,
    AdminAuditEvent AuditEvent);
