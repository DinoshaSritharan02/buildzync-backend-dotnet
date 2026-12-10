namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Actor-facing active platform announcement (includes body; no admin MFA gate).</summary>
public sealed record ActiveAnnouncementDto(
    Guid AnnouncementId,
    string Title,
    string Body,
    string Audience,
    string Status,
    DateTimeOffset? PublishedAtUtc);
