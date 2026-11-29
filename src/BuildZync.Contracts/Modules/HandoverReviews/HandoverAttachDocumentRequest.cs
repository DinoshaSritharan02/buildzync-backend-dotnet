namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>PM attaches a private package document (upload ≠ publish).</summary>
public sealed record HandoverAttachDocumentRequest(
    string DocumentRole,
    string ObjectKey,
    string MimeType,
    long SizeBytes,
    Guid? FileAssetId = null);
