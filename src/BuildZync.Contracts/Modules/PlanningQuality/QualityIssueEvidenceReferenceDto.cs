namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Quality evidence reference for Owner inspection / rectification (M6-15).
/// Never includes private object keys or public URLs.
/// </summary>
public sealed record QualityIssueEvidenceReferenceDto(
    Guid EvidenceId,
    Guid FileAssetId,
    Guid TaskId,
    Guid ProjectId,
    int EvidenceVersion,
    string ReviewStateAtLink,
    DateTimeOffset LinkedAt,
    string LinkPurpose);
