namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// Milestone/variation claim header (DB v3.2 T33).
/// Record-only — BuildZync never transfers money.
/// </summary>
public sealed record MilestoneClaim(
    Guid Id,
    Guid ProjectId,
    Guid? MilestoneId,
    string ClaimNumber,
    ClaimType ClaimType,
    long BaseAmountMinorUnits,
    long VariationAmountMinorUnits,
    long UnforeseenAmountMinorUnits,
    long TotalClaimedMinorUnits,
    ClaimStatus Status,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ApprovedAt,
    string? RejectionReason,
    Guid? SourceReferenceId,
    Guid? ApprovedByOwnerUserId,
    int ClaimVersion,
    long RowVersion,
    DateTimeOffset CreatedAt,
    IReadOnlyList<ClaimLineItem> Lines);
