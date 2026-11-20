namespace BuildZync.Domain.Modules.Execution;

public class ProjectTask
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public required string MilestoneId { get; set; }

    public required string WorkPackageId { get; set; }

    public required string TaskCode { get; set; }

    public required string Title { get; set; }

    public string? Description { get; set; }

    public string? AssignedToUserId { get; set; }

    public required string Status { get; set; }

    public string Priority { get; set; } = "Medium";

    public DateOnly PlannedStartDate { get; set; }

    public DateOnly PlannedEndDate { get; set; }

    public DateOnly? ActualStartDate { get; set; }

    public DateOnly? ActualEndDate { get; set; }

    public int CompletionPct { get; set; } = 0;

    public bool SupervisorSignedOff { get; set; } = false;

    public DateTimeOffset? SupervisorSignedOffAt { get; set; }

    public string EvidencePhotos { get; set; } = "[]";

    public string OwnerIssueStatus { get; set; } = "None";

    public string? OwnerIssueNote { get; set; }

    public DateTimeOffset? OwnerIssueFlaggedAt { get; set; }

    public string? RectificationSubtaskId { get; set; }

    public bool OwnerAccepted { get; set; } = false;

    public DateTimeOffset? OwnerAcceptedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public bool PublishedToOwner { get; set; } = false;

    public string? PublishedByPmUserId { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public DateTimeOffset? OwnerViewedAt { get; set; }

    public long RowVersion { get; set; } = 1L;
}
