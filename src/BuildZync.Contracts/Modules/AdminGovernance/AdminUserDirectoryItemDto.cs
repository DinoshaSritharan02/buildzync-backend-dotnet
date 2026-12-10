namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Admin user directory row (M7-03). Account status separate from verification;
/// no commercial project fields.
/// </summary>
public sealed record AdminUserDirectoryItemDto(
    Guid UserId,
    string PlatformRole,
    string AccountStatus,
    Guid? OrganisationId,
    string? CompanyVerificationStatus,
    long RowVersion,
    DateTimeOffset? SuspendedAtUtc,
    string? SuspensionReason);
