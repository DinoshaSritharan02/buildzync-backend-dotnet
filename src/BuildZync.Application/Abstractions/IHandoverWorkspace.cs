using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.HandoverReviews;

namespace BuildZync.Application.Abstractions;

/// <summary>Handover package store port for Active Project HTTP.</summary>
public interface IHandoverWorkspace
{
    Task<IReadOnlyList<DigitalHandover>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<DigitalHandover?> GetAsync(
        Guid projectId,
        Guid handoverId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void Save(DigitalHandover package);
}
