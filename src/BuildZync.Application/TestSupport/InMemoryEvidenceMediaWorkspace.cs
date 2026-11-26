using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local evidence media workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryEvidenceMediaWorkspace : IEvidenceMediaWorkspace
{
    private readonly ConcurrentDictionary<Guid, MediaUploadIntent> _intents = new();
    private readonly ConcurrentDictionary<Guid, FileAsset> _assets = new();
    private readonly ConcurrentDictionary<Guid, TaskEvidence> _evidence = new();

    public InMemoryEvidenceMediaWorkspace()
    {
        foreach (var source in SyntheticEvidenceFixture.AllEvidence)
        {
            _evidence[source.EvidenceId] = new TaskEvidence(
                source.EvidenceId,
                source.TaskId,
                source.ProjectId,
                source.FileAssetId,
                SyntheticFixtureIds.SupervisorUserId,
                source.EvidenceVersion,
                source.ReviewState,
                source.PublishedAt ?? DateTimeOffset.Parse("2026-11-20T12:00:00Z"),
                UploadIntentId: null,
                PublishedByPmUserId: source.PublishedAt is null
                    ? null
                    : SyntheticFixtureIds.ContractorPmUserId,
                PublishedAt: source.PublishedAt);
        }
    }

    public Task<MediaUploadIntent?> GetIntentAsync(Guid intentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _intents.TryGetValue(intentId, out var intent);
        return Task.FromResult(intent);
    }

    public Task<FileAsset?> GetAssetAsync(Guid assetId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _assets.TryGetValue(assetId, out var asset);
        return Task.FromResult(asset);
    }

    public Task<IReadOnlyList<TaskEvidence>> ListEvidenceForIntentAsync(
        Guid intentId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IReadOnlyList<TaskEvidence> list = _evidence.Values
            .Where(e => e.UploadIntentId == intentId)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<TaskEvidence?> GetEvidenceAsync(
        Guid evidenceId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _evidence.TryGetValue(evidenceId, out var evidence);
        return Task.FromResult(evidence);
    }

    public void SaveIntent(MediaUploadIntent intent)
    {
        ArgumentNullException.ThrowIfNull(intent);
        _intents[intent.Id] = intent;
    }

    public void SaveAsset(FileAsset asset)
    {
        ArgumentNullException.ThrowIfNull(asset);
        _assets[asset.Id] = asset;
    }

    public void SaveEvidence(TaskEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        _evidence[evidence.Id] = evidence;
    }
}
