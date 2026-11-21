namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>
/// Append-only contract baseline adjustment (DB v3.2 T76).
/// UNIQUE(project_id, source_type, source_id) — never double-post a variation.
/// </summary>
public sealed record ContractAdjustmentEntry(
    Guid Id,
    Guid ProjectId,
    Guid AgreementId,
    ContractAdjustmentSourceType SourceType,
    Guid SourceId,
    long AmountMinorUnits,
    Guid PostedByUserId,
    Guid? ApprovedByOwnerUserId,
    Guid? ReversesEntryId,
    DateTimeOffset PostedAt);
