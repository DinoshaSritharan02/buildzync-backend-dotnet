namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>PM day ledger — includes firm-private wages and hire rates (M6-04).</summary>
public sealed record PmDayLedgerDto(
    Guid ProjectId,
    Guid OrganisationId,
    DateOnly LedgerDate,
    int PresentHeadcount,
    decimal TotalHoursWorked,
    long LabourAccrualMinorUnits,
    long MachineryAccrualMinorUnits,
    long GrandTotalMinorUnits,
    IReadOnlyList<PmWorkforceLedgerLineDto> WorkforceLines,
    IReadOnlyList<PmMachineryLedgerLineDto> MachineryLines);

public sealed record PmWorkforceLedgerLineDto(
    Guid WorkforceMemberId,
    string FullName,
    string TradeType,
    decimal HoursWorked,
    bool IsPresent,
    long? DailyWageMinorUnits,
    long? AccruedWageMinorUnits);

public sealed record PmMachineryLedgerLineDto(
    Guid MachineryRentalId,
    string EquipmentType,
    int BillableDays,
    long? DailyRateMinorUnits,
    long? AccruedHireMinorUnits);
