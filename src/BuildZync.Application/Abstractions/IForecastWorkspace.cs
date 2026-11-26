using BuildZync.Domain.Modules.PlanningQuality.Forecasting;

namespace BuildZync.Application.Abstractions;

/// <summary>Forecast snapshot store port (M4-08). AI prediction remains gated off.</summary>
public interface IForecastWorkspace
{
    Task<IReadOnlyList<TaskForecastSnapshot>> ListAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    Task<TaskForecastSnapshot?> GetAsync(
        Guid snapshotId,
        CancellationToken cancellationToken = default);

    void Save(TaskForecastSnapshot snapshot);
}
