namespace BuildZync.Contracts.Modules.Finance;

/// <summary>PM creates a milestone/variation claim draft with optional first eligible line.</summary>
public sealed record ClaimCreateRequest(
    string ClaimNumber,
    string ClaimType,
    Guid? MilestoneId = null,
    ClaimEligibleLineRequest? Line = null);

/// <summary>Eligible commercial source to attach on create or later.</summary>
public sealed record ClaimEligibleLineRequest(
    string SourceType,
    Guid SourceId,
    string Category,
    long EligibleAmountMinorUnits,
    string Description,
    bool IsEligible = true);
