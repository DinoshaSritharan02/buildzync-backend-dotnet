namespace BuildZync.Domain.Modules.Commercial;

public class MachineryRental
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string EquipmentType { get; set; }

    public required string SupplierId { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly? EndDate { get; set; }

    public long DailyRateMinorUnits { get; set; }

    public long TotalCostMinorUnits { get; set; } = 0L;

    public bool OperatorIncluded { get; set; } = true;

    public string Status { get; set; } = "Active";

    public DateTimeOffset CreatedAt { get; set; }
}
