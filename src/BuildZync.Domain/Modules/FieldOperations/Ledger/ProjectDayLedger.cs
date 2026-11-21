namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Day ledger combining attendance + machinery hire references (M6-04).</summary>
public sealed record ProjectDayLedger(
    Guid ProjectId,
    Guid OrganisationId,
    DateOnly LedgerDate,
    int PresentHeadcount,
    decimal TotalHoursWorked,
    long LabourAccrualMinorUnits,
    long MachineryAccrualMinorUnits,
    long GrandTotalMinorUnits,
    IReadOnlyList<WorkforceLedgerLine> WorkforceLines,
    IReadOnlyList<MachineryLedgerLine> MachineryLines);
