using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.Abstractions;

/// <summary>Claim store port for Active Project HTTP (records only — no money transfer).</summary>
public interface IClaimWorkspace
{
    Task<IReadOnlyList<MilestoneClaim>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<MilestoneClaim?> GetAsync(
        Guid projectId,
        Guid claimId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void Save(MilestoneClaim claim);
}
