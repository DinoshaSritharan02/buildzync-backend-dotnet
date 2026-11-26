using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Application.Abstractions;

/// <summary>Milestone lifecycle execution state port for Active Project HTTP.</summary>
public interface IMilestoneExecutionWorkspace
{
    Task<MilestoneExecutionState?> GetAsync(
        Guid projectId,
        Guid milestoneId,
        CancellationToken cancellationToken = default);

    void Save(MilestoneExecutionState state);
}
