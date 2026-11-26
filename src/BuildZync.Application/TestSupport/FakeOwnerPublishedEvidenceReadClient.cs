using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.FieldOperations;
using BuildZync.Domain.Common;

namespace BuildZync.Application.TestSupport;

public sealed class FakeOwnerPublishedEvidenceReadClient : IOwnerPublishedEvidenceReadClient
{
    private readonly IReadOnlyList<OwnerEvidenceSource> _evidence;

    public FakeOwnerPublishedEvidenceReadClient()
        : this(SyntheticEvidenceFixture.AllEvidence)
    {
    }

    public FakeOwnerPublishedEvidenceReadClient(IReadOnlyList<OwnerEvidenceSource> evidence)
    {
        _evidence = evidence ?? throw new ArgumentNullException(nameof(evidence));
    }

    public Task<IReadOnlyList<OwnerEvidenceSource>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<OwnerEvidenceSource>>([]);

        IReadOnlyList<OwnerEvidenceSource> matched = _evidence
            .Where(e => e.ProjectId == projectId)
            .ToList();
        return Task.FromResult(matched);
    }
}
