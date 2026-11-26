using BuildZync.Application.Features.PlanningQuality;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Abstractions;

/// <summary>Active Project task planning read/update port (Dev2). Synthetic fixture or later persistence adapter.</summary>
public interface ITaskPlanningReadClient
{
    Task<IReadOnlyList<TaskPlanningSource>> ListTasksAsync(
        Guid projectId,
        Guid milestoneId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<TaskPlanningSource?> GetTaskAsync(
        Guid projectId,
        Guid milestoneId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<TaskPlanningSource?> GetTaskByIdAsync(
        Guid projectId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    /// <summary>Marks planning row published to Owner (PM publish). Returns null if missing/unauthorized.</summary>
    Task<TaskPlanningSource?> MarkPublishedToOwnerAsync(
        Guid projectId,
        Guid taskId,
        ActorContext actor,
        CancellationToken cancellationToken = default);
}
