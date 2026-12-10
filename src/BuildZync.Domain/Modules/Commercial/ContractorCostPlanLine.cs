namespace BuildZync.Domain.Modules.Commercial;

public class ContractorCostPlanLine
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string OrgId { get; set; }

    public required string Category { get; set; }

    public required string Subcategory { get; set; }

    public long PlannedCostMinorUnits { get; set; }

    public long CommittedCostMinorUnits { get; set; } = 0L;

    public long ActualCostMinorUnits { get; set; } = 0L;

    public long VarianceMinorUnits { get; set; } = 0L;

    public DateTimeOffset UpdatedAt { get; set; }
}
