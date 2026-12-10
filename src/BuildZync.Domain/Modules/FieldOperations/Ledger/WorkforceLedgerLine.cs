namespace BuildZync.Domain.Modules.FieldOperations;

public sealed record WorkforceLedgerLine(
    Guid WorkforceMemberId,
    string FullName,
    string TradeType,
    decimal HoursWorked,
    bool IsPresent,
    long? DailyWageMinorUnits,
    long? AccruedWageMinorUnits);
