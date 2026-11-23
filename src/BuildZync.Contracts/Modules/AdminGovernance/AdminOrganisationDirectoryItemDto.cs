namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Admin organisation directory row (M7-03).</summary>
public sealed record AdminOrganisationDirectoryItemDto(
    Guid OrganisationId,
    string DisplayName,
    string AccountStatus,
    string VerificationStatus,
    long RowVersion,
    DateTimeOffset? SuspendedAtUtc,
    string? SuspensionReason);
