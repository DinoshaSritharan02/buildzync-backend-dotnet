namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>DB v3.2 T63 <c>task_state_events.event_type</c> (extended with Assign/Progress for M4-02 audit).</summary>
public enum TaskStateEventType
{
    Assign = 0,
    Progress = 1,
    Submit = 2,
    Review = 3,
    Publish = 4,
    View = 5,
    Accept = 6,
    Return = 7,
    Reopen = 8,
    Block = 9,
    Unblock = 10
}
