namespace BuildZync.Domain.Modules.Administration;

public class AiPredictionSnapshot
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string ProjectId { get; set; }

    public required string JobId { get; set; }

    public string? OutputId { get; set; }

    public required string PredictionType { get; set; }

    public DateOnly AsOfDate { get; set; }

    public int HorizonDays { get; set; }

    public long? BaselineContractMinorUnits { get; set; }

    public long? ForecastTotalCostMinorUnits { get; set; }

    public long? ForecastOverrunMinorUnits { get; set; }

    public DateOnly? BaselineCompletionDate { get; set; }

    public DateOnly? ForecastCompletionDate { get; set; }

    public int? ForecastDelayDays { get; set; }

    public decimal? RiskProbability { get; set; }

    public required string InputSnapshotHash { get; set; }

    public string AssumptionsJson { get; set; } = "{}";

    public string RiskDriversJson { get; set; } = "[]";

    public string ReviewState { get; set; } = "Advisory";

    public DateTimeOffset CreatedAt { get; set; }
}
