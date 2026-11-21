namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>Governance directory organisation row (M7-03).</summary>
public sealed record PlatformOrganisationAccount(
    Guid OrganisationId,
    string DisplayName,
    OrganisationAccountStatus AccountStatus,
    CompanyVerificationStatus VerificationStatus,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SuspendedAt,
    string? SuspensionReason,
    DateTimeOffset? ReactivatedAt);
