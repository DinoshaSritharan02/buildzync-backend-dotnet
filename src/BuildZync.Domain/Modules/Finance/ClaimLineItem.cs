namespace BuildZync.Domain.Modules.Finance;

/// <summary>Source-linked claim line (DB v3.2 T73). Unique source inclusion prevents double billing.</summary>
public sealed record ClaimLineItem(
    Guid Id,
    Guid ClaimId,
    ClaimLineSourceType SourceType,
    Guid? SourceId,
    string Description,
    long AmountMinorUnits,
    ClaimLineCategory Category,
    DateTimeOffset CreatedAt);
