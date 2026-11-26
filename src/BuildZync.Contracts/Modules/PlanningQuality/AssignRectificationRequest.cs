namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>PM assigns a distinct rectification child task for an open quality issue (M5-05).</summary>
public sealed record AssignRectificationRequest(Guid RectificationTaskId);
