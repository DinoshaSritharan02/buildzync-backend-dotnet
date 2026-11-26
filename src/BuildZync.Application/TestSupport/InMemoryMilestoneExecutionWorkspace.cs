using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local milestone execution workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryMilestoneExecutionWorkspace : IMilestoneExecutionWorkspace
{
    private readonly ConcurrentDictionary<Guid, MilestoneExecutionState> _milestones;

    public InMemoryMilestoneExecutionWorkspace()
        : this(SyntheticTaskExecutionFixture.SeedMilestones)
    {
    }

    public InMemoryMilestoneExecutionWorkspace(IEnumerable<MilestoneExecutionState> seed)
    {
        _milestones = new ConcurrentDictionary<Guid, MilestoneExecutionState>(
            seed.ToDictionary(m => m.MilestoneId));
    }

    public Task<MilestoneExecutionState?> GetAsync(
        Guid projectId,
        Guid milestoneId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_milestones.TryGetValue(milestoneId, out var state) || state.ProjectId != projectId)
            return Task.FromResult<MilestoneExecutionState?>(null);

        return Task.FromResult<MilestoneExecutionState?>(state);
    }

    public void Save(MilestoneExecutionState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        _milestones[state.MilestoneId] = state;
    }
}
