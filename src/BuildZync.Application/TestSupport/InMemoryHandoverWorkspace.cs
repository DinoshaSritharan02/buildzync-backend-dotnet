using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local handover workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryHandoverWorkspace : IHandoverWorkspace
{
    private readonly ConcurrentDictionary<Guid, DigitalHandover> _items;

    public InMemoryHandoverWorkspace()
        : this(SyntheticHandoverFixture.SeedPackages)
    {
    }

    public InMemoryHandoverWorkspace(IEnumerable<DigitalHandover> seed)
    {
        _items = new ConcurrentDictionary<Guid, DigitalHandover>(
            seed.ToDictionary(p => p.Id));
    }

    public Task<IReadOnlyList<DigitalHandover>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<DigitalHandover>>([]);

        IReadOnlyList<DigitalHandover> list = _items.Values
            .Where(p => p.ProjectId == projectId)
            .OrderBy(p => p.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<DigitalHandover?> GetAsync(
        Guid projectId,
        Guid handoverId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<DigitalHandover?>(null);

        if (!_items.TryGetValue(handoverId, out var package) || package.ProjectId != projectId)
            return Task.FromResult<DigitalHandover?>(null);

        return Task.FromResult<DigitalHandover?>(package);
    }

    public void Save(DigitalHandover package)
    {
        ArgumentNullException.ThrowIfNull(package);
        _items[package.Id] = package;
    }
}
