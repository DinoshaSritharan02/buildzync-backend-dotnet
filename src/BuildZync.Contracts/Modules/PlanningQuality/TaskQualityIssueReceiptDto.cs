namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Provisional receipt after a task-linked quality issue transition (M5-05 / M6-15).</summary>
public sealed record TaskQualityIssueReceiptDto(
    Guid TaskId,
    Guid ProjectId,
    Guid MilestoneId,
    string IssueStatus,
    int RoundNo,
    bool OwnerAccepted,
    bool PublishedToOwner,
    bool RectificationEvidenceRepublished,
    string? LatestIssueNote,
    Guid DefectEventId,
    string DefectEventType,
    Guid? EvidenceFileId);
