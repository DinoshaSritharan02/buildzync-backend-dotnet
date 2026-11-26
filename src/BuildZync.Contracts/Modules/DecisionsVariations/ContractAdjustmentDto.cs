namespace BuildZync.Contracts.Modules.DecisionsVariations;

/// <summary>Append-only contract baseline adjustment row.</summary>
public sealed record ContractAdjustmentDto(
    Guid AdjustmentId,
    Guid ProjectId,
    Guid AgreementId,
    string SourceType,
    Guid SourceId,
    long AmountMinorUnits,
    Guid PostedByUserId,
    Guid? ApprovedByOwnerUserId,
    DateTimeOffset PostedAtUtc);
