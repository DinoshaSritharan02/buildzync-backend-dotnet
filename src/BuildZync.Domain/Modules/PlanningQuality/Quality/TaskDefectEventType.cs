namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

/// <summary>DB v3.2 T64 <c>task_defect_events.event_type</c> (+ Republished for M5-05 re-inspection).</summary>
public enum TaskDefectEventType
{
    Flagged = 0,
    Assigned = 1,
    Rectified = 2,
    Republished = 3,
    Reopened = 4,
    Resolved = 5
}
