namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>Completed private file asset — ObjectKey never returned on Owner paths.</summary>
public sealed record MediaAssetDto(
    Guid AssetId,
    Guid IntentId,
    Guid ProjectId,
    string AccessClass,
    string MimeType,
    long SizeBytes,
    string StorageState);
