namespace BuildZync.Domain.Modules.AdminGovernance;

public enum AnnouncementDeliveryStatus
{
    Queued = 0,
    Sent = 1,
    Delivered = 2,
    Failed = 3,
    Retrying = 4
}
