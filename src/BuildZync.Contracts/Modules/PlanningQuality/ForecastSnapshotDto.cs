namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Forecast-ready snapshot summary (M4-08). No AI prediction payload.</summary>
public sealed record ForecastSnapshotDto(
    Guid SnapshotId,
    Guid OrganisationId,
    Guid ProjectId,
    int RevisionNumber,
    bool IsBaseline,
    Guid? BaselineSnapshotId,
    string ContentHash,
    string Notes,
    DateTimeOffset CapturedAtUtc,
    int TaskCount);
