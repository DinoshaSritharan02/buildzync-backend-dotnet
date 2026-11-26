namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Owner accepts a milestone under review (exact row version).</summary>
public sealed record MilestoneAcceptRequest(long ExpectedRowVersion);
