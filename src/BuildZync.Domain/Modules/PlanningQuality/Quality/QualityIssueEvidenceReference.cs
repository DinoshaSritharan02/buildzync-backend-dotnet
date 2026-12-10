namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>
/// Immutable evidence reference captured for a task-linked quality issue (M6-15).
/// Stores file-asset identity only — never private object keys or public URLs.
/// </summary>
public sealed record QualityIssueEvidenceReference(
    Guid EvidenceId,
    Guid FileAssetId,
    Guid TaskId,
    Guid ProjectId,
    int EvidenceVersion,
    string ReviewStateAtLink,
    DateTimeOffset LinkedAt,
    string LinkPurpose);
