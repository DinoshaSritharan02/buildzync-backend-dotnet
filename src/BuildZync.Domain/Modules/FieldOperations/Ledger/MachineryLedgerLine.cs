namespace BuildZync.Domain.Modules.FieldOperations;

public sealed record MachineryLedgerLine(
    Guid MachineryRentalId,
    string EquipmentType,
    int BillableDays,
    long? DailyRateMinorUnits,
    long? AccruedHireMinorUnits);
