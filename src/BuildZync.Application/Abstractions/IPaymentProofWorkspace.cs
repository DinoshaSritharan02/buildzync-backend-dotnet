using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.Abstractions;

/// <summary>External remittance proof store port (records only — no money transfer).</summary>
public interface IPaymentProofWorkspace
{
    Task<IReadOnlyList<ExternalPaymentRecord>> ListForClaimAsync(
        Guid projectId,
        Guid claimId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<ExternalPaymentRecord?> GetAsync(
        Guid projectId,
        Guid paymentRecordId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void Save(ExternalPaymentRecord record, ExternalPaymentEvent paymentEvent);
}
