namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// Eligibility snapshot for a claimable commercial source (M6-08).
/// Only <see cref="IsEligible"/> sources with positive approved amounts may enter a claim.
/// </summary>
public sealed record ClaimEligibilitySource(
    ClaimLineSourceType SourceType,
    Guid SourceId,
    ClaimLineCategory Category,
    long EligibleAmountMinorUnits,
    bool IsEligible,
    string Description);
