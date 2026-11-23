namespace BuildZync.Contracts.Modules.FieldOperations;

/// <summary>
/// Owner published-only evidence projection (M5-04).
/// Exposes asset id for authorised download grant — never raw private object keys or wages.
/// </summary>
public sealed record OwnerPublishedEvidenceDto(
    Guid EvidenceId,
    Guid TaskId,
    Guid ProjectId,
    Guid FileAssetId,
    int EvidenceVersion,
    DateTimeOffset PublishedAt);
