namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>
/// Private handover document reference. ObjectKey is never Owner-projected.
/// </summary>
public sealed record HandoverPackageDocument(
    Guid FileAssetId,
    string DocumentRole,
    string ObjectKey,
    string MimeType,
    long SizeBytes);
