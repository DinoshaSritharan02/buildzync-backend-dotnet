namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Provisional Owner flag-defect request (API v2.4 register).
/// Uses evidence file asset id — never a public photo URL / object key.
/// </summary>
public sealed record TaskDefectFlagRequest(
    string IssueNote,
    Guid? EvidenceFileId = null);
