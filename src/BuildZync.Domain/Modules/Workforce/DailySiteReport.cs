namespace BuildZync.Domain.Modules.Workforce;

public class DailySiteReport
{
    public required string Id { get; set; }

    public required string ProjectId { get; set; }

    public DateOnly ReportDate { get; set; }

    public required string WeatherCondition { get; set; }

    public decimal? TemperatureC { get; set; }

    public required string SiteSupervisorUserId { get; set; }

    public required string SummaryOfWork { get; set; }

    public int LabourHeadcount { get; set; }

    public string? MachineryOnSite { get; set; }

    public string? DeliveriesReceived { get; set; }

    public string? DelaysOrStoppages { get; set; }

    public string SafetyIncidents { get; set; } = "None";

    public string Photos { get; set; } = "[]";

    public string Status { get; set; } = "Submitted";

    public DateTimeOffset? PmApprovedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public int VersionNo { get; set; } = 1;

    public string? ReviewedByPmUserId { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    public DateTimeOffset? PublishedAt { get; set; }

    public string? PublishedByPmUserId { get; set; }

    public string? ReturnReason { get; set; }

    public long RowVersion { get; set; } = 1L;
}
