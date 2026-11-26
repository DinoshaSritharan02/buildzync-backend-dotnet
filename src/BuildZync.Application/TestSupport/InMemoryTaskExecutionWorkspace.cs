using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local task execution workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryTaskExecutionWorkspace : ITaskExecutionWorkspace
{
    private readonly ConcurrentDictionary<Guid, TaskExecutionState> _tasks;

    public InMemoryTaskExecutionWorkspace()
        : this(SyntheticTaskExecutionFixture.SeedTasks)
    {
    }

    public InMemoryTaskExecutionWorkspace(IEnumerable<TaskExecutionState> seed)
    {
        _tasks = new ConcurrentDictionary<Guid, TaskExecutionState>(
            seed.ToDictionary(t => t.TaskId));
    }

    public Task<TaskExecutionState?> GetAsync(
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_tasks.TryGetValue(taskId, out var state) || state.ProjectId != projectId)
            return Task.FromResult<TaskExecutionState?>(null);

        return Task.FromResult<TaskExecutionState?>(state);
    }

    public void Save(TaskExecutionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _tasks[state.TaskId] = state;
    }
}
