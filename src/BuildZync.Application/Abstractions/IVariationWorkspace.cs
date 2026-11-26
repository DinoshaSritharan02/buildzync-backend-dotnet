using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Application.Abstractions;

/// <summary>Variation store port for Active Project HTTP.</summary>
public interface IVariationWorkspace
{
    Task<IReadOnlyList<VariationRequest>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<VariationRequest?> GetAsync(
        Guid projectId,
        Guid variationId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void Save(VariationRequest variation);

    Task<IReadOnlyList<ContractAdjustmentEntry>> ListAdjustmentsAsync(
        Guid projectId,
        CancellationToken cancellationToken = default);

    void SaveAdjustment(ContractAdjustmentEntry adjustment);
}
