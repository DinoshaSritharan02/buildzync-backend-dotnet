namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Machinery hire row for PM ledger (M6-04). Daily rates are firm-private.</summary>
public sealed record MachineryRentalDto(
    Guid RentalId,
    Guid ProjectId,
    Guid OrganisationId,
    string EquipmentType,
    Guid SupplierVendorId,
    DateOnly StartDate,
    DateOnly? EndDate,
    long DailyRateMinorUnits,
    bool OperatorIncluded,
    string Status);
