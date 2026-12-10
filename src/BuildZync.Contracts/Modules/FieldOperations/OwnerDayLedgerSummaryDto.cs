namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>
/// Owner published-only headcount/hours summary (M6-04).
/// No PM-internal wages, rates or hire accruals.
/// </summary>
public sealed record OwnerDayLedgerSummaryDto(
    Guid ProjectId,
    DateOnly LedgerDate,
    int PresentHeadcount,
    decimal TotalHoursWorked,
    DateTimeOffset PublishedAt);
