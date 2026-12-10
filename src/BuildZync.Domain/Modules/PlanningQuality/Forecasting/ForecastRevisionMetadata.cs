namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>Revision metadata for forecast-ready snapshots — stable for historical comparison.</summary>
public sealed record ForecastRevisionMetadata(
    int RevisionNumber,
    Guid? BaselineSnapshotId,
    bool IsBaseline,
    DateTimeOffset CapturedAt,
    Guid CapturedByUserId,
    string ContentHash,
    string Notes);
