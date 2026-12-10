using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Application.Abstractions;

/// <summary>Task lifecycle execution state port for Active Project HTTP.</summary>
public interface ITaskExecutionWorkspace
{
    Task<TaskExecutionState?> GetAsync(
        Guid projectId,
        Guid taskId,
        CancellationToken cancellationToken = default);

    void Save(TaskExecutionState state);
}
