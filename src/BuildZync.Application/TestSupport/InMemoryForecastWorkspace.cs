using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.PlanningQuality.Forecasting;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local forecast snapshot workspace (M4-08).</summary>
public sealed class InMemoryForecastWorkspace : IForecastWorkspace
{
    private readonly ConcurrentDictionary<Guid, TaskForecastSnapshot> _snapshots = new();

    public Task<IReadOnlyList<TaskForecastSnapshot>> ListAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<TaskForecastSnapshot> list = _snapshots.Values
            .Where(s => s.ProjectId == projectId)
            .OrderBy(s => s.Revision.CapturedAt)
            .ThenBy(s => s.Revision.RevisionNumber)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<TaskForecastSnapshot?> GetAsync(
        Guid snapshotId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _snapshots.TryGetValue(snapshotId, out var snapshot);
        return Task.FromResult(snapshot);
    }

    public void Save(TaskForecastSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        _snapshots[snapshot.SnapshotId] = snapshot;
    }
}
