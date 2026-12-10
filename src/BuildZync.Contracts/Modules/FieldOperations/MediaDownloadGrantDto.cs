namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>
/// Short-lived authorised download grant. Never returns object keys or public URLs.
/// </summary>
public sealed record MediaDownloadGrantDto(
    Guid FileAssetId,
    Guid ActorUserId,
    DateTimeOffset ExpiresAtUtc,
    string Purpose);
