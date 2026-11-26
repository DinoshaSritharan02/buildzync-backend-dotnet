using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Application.Abstractions;

/// <summary>
/// In-memory / adapter workspace for task-linked quality issue state (M5-05 / M6-15 HTTP slice).
/// Not a standalone snag product.
/// </summary>
public interface ITaskQualityIssueWorkspace
{
    TaskQualityIssueState GetOrCreate(
        Guid taskId,
        Guid projectId,
        Guid milestoneId,
        bool publishedToOwner);

    TaskQualityIssueState? Get(Guid taskId);

    IReadOnlyList<TaskQualityIssueState> ListForProject(Guid projectId);

    void Save(TaskQualityIssueState state);
}
