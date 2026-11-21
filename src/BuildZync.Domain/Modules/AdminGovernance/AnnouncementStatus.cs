namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Platform announcement lifecycle (ADM-FR-NOTIF / M7-05).
/// Audience/payload version is immutable after <see cref="Published"/>.
/// </summary>
public enum AnnouncementStatus
{
    Draft = 0,
    Validated = 1,
    Published = 2,
    DeliveryQueued = 3,
    Delivered = 4,
    PartialFailure = 5,
    Withdrawn = 6
}
