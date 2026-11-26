namespace BuildZync.Domain.Modules.PlanningQuality;

/// <summary>
/// WBS, milestones, tasks, dependencies and quality defect events (M4–M5).
/// M4-01: <see cref="Wbs.WbsHierarchyValidator"/>.
/// M4-02: <see cref="Execution.TaskLifecycleService"/> / <see cref="Execution.MilestoneLifecycleService"/>.
/// M4-08: <see cref="Forecasting.TaskForecastSnapshotService"/> (AI forecasts gated off).
/// M5-05: <see cref="Quality.TaskQualityIssueService"/> (task-linked; no standalone snag).
/// M6-15: <see cref="Quality.TaskQualityIssueEvidenceLinker"/> /
/// <see cref="Quality.QualityIssueNotificationService"/> (evidence + outbox references).
/// </summary>
public static class PlanningQualityModule
{
    public const string Name = "PlanningQuality";
}
