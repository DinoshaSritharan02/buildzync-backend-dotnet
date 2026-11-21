namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>Successful mutation: new state + append-only audit event.</summary>
public sealed record TaskLifecycleChange(
    TaskExecutionState State,
    TaskStateEvent AuditEvent);
