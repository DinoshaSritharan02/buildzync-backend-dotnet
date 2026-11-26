using BuildZync.Application.Features.FieldOperations;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Abstractions;

/// <summary>Owner published evidence source port (M5-04 HTTP).</summary>
public interface IOwnerPublishedEvidenceReadClient
{
    Task<IReadOnlyList<OwnerEvidenceSource>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);
}
