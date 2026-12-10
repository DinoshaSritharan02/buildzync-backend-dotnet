namespace BuildZync.Domain.Modules.Workforce;

public class WorkforceMember
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public string? AssignedProjectId { get; set; }

    public required string FullName { get; set; }

    public required string TradeType { get; set; }

    public required string SkillLevel { get; set; }

    public long DailyWageMinorUnits { get; set; }

    public string? NicOrRegNumber { get; set; }

    public string? Phone { get; set; }

    public string Status { get; set; } = "Active";

    public DateTimeOffset CreatedAt { get; set; }
}
