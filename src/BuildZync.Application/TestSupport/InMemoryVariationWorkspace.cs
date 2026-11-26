using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local variation workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryVariationWorkspace : IVariationWorkspace
{
    private readonly ConcurrentDictionary<Guid, VariationRequest> _items;
    private readonly ConcurrentDictionary<Guid, ContractAdjustmentEntry> _adjustments = new();

    public InMemoryVariationWorkspace()
        : this(SyntheticVariationFixture.SeedVariations)
    {
    }

    public InMemoryVariationWorkspace(IEnumerable<VariationRequest> seed)
    {
        _items = new ConcurrentDictionary<Guid, VariationRequest>(
            seed.ToDictionary(v => v.Id));
    }

    public Task<IReadOnlyList<VariationRequest>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<VariationRequest>>([]);

        IReadOnlyList<VariationRequest> list = _items.Values
            .Where(v => v.ProjectId == projectId)
            .OrderBy(v => v.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<VariationRequest?> GetAsync(
        Guid projectId,
        Guid variationId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<VariationRequest?>(null);

        if (!_items.TryGetValue(variationId, out var item) || item.ProjectId != projectId)
            return Task.FromResult<VariationRequest?>(null);

        return Task.FromResult<VariationRequest?>(item);
    }

    public void Save(VariationRequest variation)
    {
        ArgumentNullException.ThrowIfNull(variation);
        _items[variation.Id] = variation;
    }

    public Task<IReadOnlyList<ContractAdjustmentEntry>> ListAdjustmentsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ContractAdjustmentEntry> list = _adjustments.Values
            .Where(a => a.ProjectId == projectId)
            .OrderBy(a => a.PostedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public void SaveAdjustment(ContractAdjustmentEntry adjustment)
    {
        ArgumentNullException.ThrowIfNull(adjustment);
        _adjustments[adjustment.Id] = adjustment;
    }
}
