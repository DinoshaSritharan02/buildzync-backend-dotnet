namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>Immutable task evidence row (DB v3.2 T62) — created only on explicit submit.</summary>
public sealed record TaskEvidence(
    Guid Id,
    Guid TaskId,
    Guid ProjectId,
    Guid FileAssetId,
    Guid SubmittedByUserId,
    int EvidenceVersion,
    EvidenceReviewState ReviewState,
    DateTimeOffset CreatedAt,
    Guid? UploadIntentId = null,
    Guid? PublishedByPmUserId = null,
    DateTimeOffset? PublishedAt = null);
