namespace BuildZync.Domain.Modules.Projects;

public class Project
{
    public required string Id { get; set; }

    public string? OwnerUserId { get; set; }

    public string? AwardedContractorOrgId { get; set; }

    public required string Title { get; set; }

    public required string ProjectCode { get; set; }

    public required string ProjectType { get; set; }

    public required string Location { get; set; }

    public required string District { get; set; }

    public DateOnly? StartDate { get; set; }

    public DateOnly? ExpectedCompletionDate { get; set; }

    public int RequestedHandoverMonths { get; set; } = 12;

    public string CurrentPhase { get; set; } = "Draft";

    public long? BaselineBudgetMinorUnits { get; set; }

    public long ApprovedContractMinorUnits { get; set; }

    public long TotalPaidMinorUnits { get; set; }

    public required string Status { get; set; }

    public int DraftReadinessPct { get; set; }

    public bool IsPrivateTender { get; set; }

    public required DateTimeOffset CreatedAt { get; set; }

    public required DateTimeOffset UpdatedAt { get; set; }

    public string OriginType { get; set; } = "OwnerCreated";

    public string? PrivateOwnerLinkStatus { get; set; }

    public DateOnly? OwnerRequiredStartDate { get; set; }

    public long RowVersion { get; set; } = 1;
}
