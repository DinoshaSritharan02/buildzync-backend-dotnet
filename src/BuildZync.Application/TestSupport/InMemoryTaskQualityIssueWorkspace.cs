using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local quality issue state for synthetic HTTP tests (not production persistence).</summary>
public sealed class InMemoryTaskQualityIssueWorkspace : ITaskQualityIssueWorkspace
{
    private readonly ConcurrentDictionary<Guid, TaskQualityIssueState> _states = new();

    public TaskQualityIssueState GetOrCreate(
        Guid taskId,
        Guid projectId,
        Guid milestoneId,
        bool publishedToOwner)
    {
        return _states.GetOrAdd(
            taskId,
            _ => TaskQualityIssueState.Healthy(taskId, projectId, milestoneId, publishedToOwner));
    }

    public void Save(TaskQualityIssueState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _states[state.TaskId] = state;
    }
}
