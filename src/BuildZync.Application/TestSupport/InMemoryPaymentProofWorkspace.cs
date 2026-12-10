using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local remittance proof workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryPaymentProofWorkspace : IPaymentProofWorkspace
{
    private readonly ConcurrentDictionary<Guid, ExternalPaymentRecord> _records = new();
    private readonly ConcurrentDictionary<Guid, PaymentAllocation> _allocations = new();
    private readonly ConcurrentBag<ExternalPaymentEvent> _events = [];

    public Task<IReadOnlyList<ExternalPaymentRecord>> ListForClaimAsync(
        Guid projectId,
        Guid claimId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<ExternalPaymentRecord>>([]);

        IReadOnlyList<ExternalPaymentRecord> list = _records.Values
            .Where(r => r.ProjectId == projectId && r.ClaimId == claimId)
            .OrderBy(r => r.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<ExternalPaymentRecord?> GetAsync(
        Guid projectId,
        Guid paymentRecordId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<ExternalPaymentRecord?>(null);

        if (!_records.TryGetValue(paymentRecordId, out var record) || record.ProjectId != projectId)
            return Task.FromResult<ExternalPaymentRecord?>(null);

        return Task.FromResult<ExternalPaymentRecord?>(record);
    }

    public Task<IReadOnlyList<PaymentAllocation>> ListAllocationsForClaimAsync(
        Guid claimId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<PaymentAllocation> list = _allocations.Values
            .Where(a => a.ClaimId == claimId)
            .OrderBy(a => a.CreatedAt)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<IReadOnlyList<ExternalPaymentEvent>> ListEventsForProjectAsync(
        Guid projectId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<ExternalPaymentEvent> list = _events
            .Where(e => e.ProjectId == projectId)
            .OrderBy(e => e.OccurredAt)
            .ToList();
        return Task.FromResult(list);
    }

    public void Save(
        ExternalPaymentRecord record,
        ExternalPaymentEvent paymentEvent,
        PaymentAllocation? allocation = null)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(paymentEvent);
        _records[record.Id] = record;
        _events.Add(paymentEvent);
        if (allocation is not null)
            _allocations[allocation.Id] = allocation;
    }

    public void SaveReconcile(
        MilestoneClaim claim,
        ExternalPaymentEvent reconcileEvent,
        IReadOnlyList<ExternalPaymentRecord> stampedProofs)
    {
        ArgumentNullException.ThrowIfNull(claim);
        ArgumentNullException.ThrowIfNull(reconcileEvent);
        ArgumentNullException.ThrowIfNull(stampedProofs);
        foreach (var proof in stampedProofs)
            _records[proof.Id] = proof;
        _events.Add(reconcileEvent);
    }
}
