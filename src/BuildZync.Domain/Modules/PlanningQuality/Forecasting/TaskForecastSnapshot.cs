namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

/// <summary>
/// Immutable forecast-ready project task snapshot (M4-08).
/// Does not contain AI prediction outputs; AI execution remains gated off.
/// </summary>
public sealed record TaskForecastSnapshot(
    Guid SnapshotId,
    Guid OrganisationId,
    Guid ProjectId,
    ForecastRevisionMetadata Revision,
    IReadOnlyList<TaskForecastSnapshotEntry> Tasks);
