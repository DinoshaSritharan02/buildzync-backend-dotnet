namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

public sealed record TaskQualityIssueChange(
    TaskQualityIssueState State,
    TaskDefectEvent AuditEvent);
