namespace BuildZync.Domain.Modules.FieldOperations.Media;

/// <summary>Short-lived authorised download grant — never a permanent public URL.</summary>
public sealed record ObjectAccessGrant(
    Guid FileAssetId,
    Guid ActorUserId,
    DateTimeOffset ExpiresAt,
    string Purpose);
