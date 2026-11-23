using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Governance directory user row (metadata). No commercial project authority fields.
/// </summary>
public sealed record PlatformUserAccount(
    Guid UserId,
    ActorRole PlatformRole,
    PlatformAccountStatus AccountStatus,
    Guid? OrganisationId,
    CompanyVerificationStatus? CompanyVerificationStatus,
    long RowVersion,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SuspendedAt,
    string? SuspensionReason,
    DateTimeOffset? ReactivatedAt);
