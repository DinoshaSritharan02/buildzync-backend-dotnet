namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Create a forecast revision against an existing baseline (exact next revision number).</summary>
public sealed record ForecastRevisionCreateRequest(
    Guid BaselineSnapshotId,
    int ExpectedNextRevisionNumber,
    string Notes = "revision");
