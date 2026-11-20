namespace BuildZync.Domain.Modules.Procurement;

public class DecisionOption
{
    public required string Id { get; set; }

    public required string DecisionItemId { get; set; }

    public required string OptionName { get; set; }

    public required string Brand { get; set; }

    public string? SupplierName { get; set; }

    public long UnitCostImpactMinorUnits { get; set; } = 0L;

    public required string ImageUrl { get; set; }

    public string? Description { get; set; }

    public bool IsRecommended { get; set; } = false;

    public bool IsSelected { get; set; } = false;

    public DateTimeOffset CreatedAt { get; set; }
}
