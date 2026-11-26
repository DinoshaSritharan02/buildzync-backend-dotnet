using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

/// <summary>
/// In-memory mutable task planning client for synthetic HTTP tests.
/// </summary>
public sealed class FakeTaskPlanningReadClient : ITaskPlanningReadClient
{
    private readonly List<TaskPlanningSource> _tasks;

    public FakeTaskPlanningReadClient()
        : this(SyntheticPlanningFixture.AllTasks)
    {
    }

    public FakeTaskPlanningReadClient(IEnumerable<TaskPlanningSource> tasks)
    {
        _tasks = tasks?.ToList() ?? throw new ArgumentNullException(nameof(tasks));
    }

    public Task<IReadOnlyList<TaskPlanningSource>> ListTasksAsync(
        Guid projectId,
        Guid milestoneId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<TaskPlanningSource>>([]);

        IReadOnlyList<TaskPlanningSource> matched = _tasks
            .Where(t => t.ProjectId == projectId && t.MilestoneId == milestoneId)
            .ToList();
        return Task.FromResult(matched);
    }

    public Task<TaskPlanningSource?> GetTaskAsync(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<TaskPlanningSource?>(null);

        var task = _tasks.FirstOrDefault(t =>
            t.ProjectId == projectId &&
            t.MilestoneId == milestoneId &&
            t.TaskId == taskId);
        return Task.FromResult(task);
    }

    public Task<TaskPlanningSource?> GetTaskByIdAsync(
        Guid projectId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<TaskPlanningSource?>(null);

        var task = _tasks.FirstOrDefault(t => t.ProjectId == projectId && t.TaskId == taskId);
        return Task.FromResult(task);
    }

    public Task<TaskPlanningSource?> MarkPublishedToOwnerAsync(
        Guid projectId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (actor.Role != ActorRole.ContractorPm || !actor.IsAssignedTo(projectId))
            return Task.FromResult<TaskPlanningSource?>(null);

        var index = _tasks.FindIndex(t => t.ProjectId == projectId && t.TaskId == taskId);
        if (index < 0)
            return Task.FromResult<TaskPlanningSource?>(null);

        var updated = _tasks[index] with { PublishedToOwner = true };
        _tasks[index] = updated;
        return Task.FromResult<TaskPlanningSource?>(updated);
    }
}
