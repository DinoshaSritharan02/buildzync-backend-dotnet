namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Retry or acknowledge an announcement delivery attempt (M7-05). Terminal Sent/Delivered is idempotent.</summary>
public sealed record AdminAnnouncementDeliveryRetryRequest(
    bool DeliverySucceeded,
    string? ErrorCode = null);
