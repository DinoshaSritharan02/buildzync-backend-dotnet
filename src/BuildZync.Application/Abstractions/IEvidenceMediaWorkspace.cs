using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.Abstractions;

/// <summary>Evidence upload intent / asset / task-evidence store for Active Project HTTP.</summary>
public interface IEvidenceMediaWorkspace
{
    Task<MediaUploadIntent?> GetIntentAsync(Guid intentId, CancellationToken cancellationToken = default);

    Task<FileAsset?> GetAssetAsync(Guid assetId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<TaskEvidence>> ListEvidenceForIntentAsync(
        Guid intentId,
        CancellationToken cancellationToken = default);

    Task<TaskEvidence?> GetEvidenceAsync(
        Guid evidenceId,
        CancellationToken cancellationToken = default);

    void SaveIntent(MediaUploadIntent intent);

    void SaveAsset(FileAsset asset);

    void SaveEvidence(TaskEvidence evidence);
}
