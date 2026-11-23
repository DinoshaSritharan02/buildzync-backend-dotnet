namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>
/// Formal variation request (DB v3.2 T40).
/// Owner decides on an exact proposal version; baseline apply is once-only via contract_adjustment_entries.
/// </summary>
public sealed record VariationRequest(
    Guid Id,
    Guid ProjectId,
    string RequestCode,
    string Title,
    string Description,
    long CostImpactMinorUnits,
    int TimeImpactDays,
    VariationInitiatorRole InitiatorRole,
    Guid InitiatorUserId,
    VariationStatus Status,
    VariationPartyDecision OwnerApprovalStatus,
    VariationPartyDecision ContractorApprovalStatus,
    bool AppliedToContract,
    DateTimeOffset? ApprovedAt,
    Guid? DecidedByOwnerUserId,
    string? RejectionReason,
    int ProposalVersion,
    long RowVersion,
    DateTimeOffset CreatedAt,
    IReadOnlyList<VariationLineItem> Lines);
