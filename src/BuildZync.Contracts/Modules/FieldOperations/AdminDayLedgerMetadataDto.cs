namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Admin metadata-only day ledger projection (M6-04). No commercial amounts.</summary>
public sealed record AdminDayLedgerMetadataDto(
    Guid ProjectId,
    DateOnly LedgerDate,
    int WorkforceLineCount,
    int PresentHeadcount,
    int MachineryLineCount);
