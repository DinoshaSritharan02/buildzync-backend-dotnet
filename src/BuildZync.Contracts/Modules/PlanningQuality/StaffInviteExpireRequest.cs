namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Marks a pending invite Expired when asOfUtc is past ExpiresAt.
/// asOfUtc defaults to server UTC when omitted (cron-shaped).
/// </summary>
public sealed record StaffInviteExpireRequest(DateTimeOffset? AsOfUtc = null);