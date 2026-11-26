namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Register active-on-site plant hire for the PM day ledger (M6-04). Rates stay firm-private.</summary>
public sealed record MachineryRentalRegisterRequest(
    string EquipmentType,
    Guid SupplierVendorId,
    DateOnly StartDate,
    long DailyRateMinorUnits,
    bool OperatorIncluded = false,
    DateOnly? EndDate = null);
