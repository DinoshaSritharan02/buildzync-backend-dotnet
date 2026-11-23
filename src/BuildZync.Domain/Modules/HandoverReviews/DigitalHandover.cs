namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>
/// Versioned digital handover package (DB v3.2 T41).
/// Upload alone never publishes — checklist + evidence must be assembled first.
/// </summary>
public sealed record DigitalHandover(
    Guid Id,
    Guid ProjectId,
    HandoverStatus Status,
    int PackageVersion,
    Guid HandedOverByPmUserId,
    Guid? CompletionFileAssetId,
    Guid? WarrantyFileAssetId,
    DateOnly? KeysHandedOverDate,
    bool FinalPaymentCleared,
    string? ReturnReason,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? AcceptedByOwnerAt,
    Guid? AcknowledgedByOwnerUserId,
    bool IsFinalLocked,
    long RowVersion,
    DateTimeOffset CreatedAt,
    IReadOnlyList<HandoverChecklistItem> Checklist,
    IReadOnlyList<HandoverPackageDocument> PrivateDocuments);
