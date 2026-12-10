namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>Plant hire row (DB v3.2 T37). Daily rates are firm-private commercial fields.</summary>
public sealed record MachineryRental(
    Guid Id,
    Guid ProjectId,
    Guid OrganisationId,
    string EquipmentType,
    Guid SupplierVendorId,
    DateOnly StartDate,
    DateOnly? EndDate,
    long DailyRateMinorUnits,
    bool OperatorIncluded,
    MachineryRentalStatus Status);
