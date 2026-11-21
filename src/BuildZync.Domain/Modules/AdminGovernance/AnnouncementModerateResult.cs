namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed record AnnouncementModerateResult(
    PlatformAnnouncement Announcement,
    AdminAuditEvent AuditEvent);
