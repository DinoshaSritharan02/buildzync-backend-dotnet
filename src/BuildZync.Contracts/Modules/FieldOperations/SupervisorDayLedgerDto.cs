namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>
/// Supervisor operational day ledger (M6-04).
/// Intentionally omits wages, labour rates, hire rates and accruals.
/// </summary>
public sealed record SupervisorDayLedgerDto(
    Guid ProjectId,
    DateOnly LedgerDate,
    int PresentHeadcount,
    decimal TotalHoursWorked,
    IReadOnlyList<SupervisorWorkforceLedgerLineDto> WorkforceLines,
    IReadOnlyList<SupervisorMachineryLedgerLineDto> MachineryLines);

public sealed record SupervisorWorkforceLedgerLineDto(
    Guid WorkforceMemberId,
    string FullName,
    string TradeType,
    decimal HoursWorked,
    bool IsPresent);

public sealed record SupervisorMachineryLedgerLineDto(
    Guid MachineryRentalId,
    string EquipmentType,
    int BillableDays);
