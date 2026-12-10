using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local claim workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryClaimWorkspace : IClaimWorkspace
{
    private readonly ConcurrentDictionary<Guid, MilestoneClaim> _items;

    public InMemoryClaimWorkspace()
        : this(SyntheticClaimFixture.SeedClaims)
    {
    }

    public InMemoryClaimWorkspace(IEnumerable<MilestoneClaim> seed)
    {
        _items = new ConcurrentDictionary<Guid, MilestoneClaim>(
            seed.ToDictionary(c => c.Id));
    }

    public Task<IReadOnlyList<MilestoneClaim>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<MilestoneClaim>>([]);

        IReadOnlyList<MilestoneClaim> list = _items.Values
            .Where(c => c.ProjectId == projectId)
            .OrderBy(c => c.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<MilestoneClaim?> GetAsync(
        Guid projectId,
        Guid claimId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<MilestoneClaim?>(null);

        if (!_items.TryGetValue(claimId, out var item) || item.ProjectId != projectId)
            return Task.FromResult<MilestoneClaim?>(null);

        return Task.FromResult<MilestoneClaim?>(item);
    }

    public void Save(MilestoneClaim claim)
    {
        ArgumentNullException.ThrowIfNull(claim);
        _items[claim.Id] = claim;
    }
}
