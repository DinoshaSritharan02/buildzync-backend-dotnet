namespace BuildZync.Domain.Modules.Documents;

/// <summary>Short-lived authorised download grant — never a public URL.</summary>
public sealed record DocumentAccessGrant(
    Guid RevisionId,
    Guid FileAssetId,
    Guid ActorUserId,
    DateTimeOffset ExpiresAt,
    string Purpose);
