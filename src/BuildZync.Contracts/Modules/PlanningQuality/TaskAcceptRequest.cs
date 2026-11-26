namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Owner accept request — optional expected issue round for stale rejection (M6-15).</summary>
public sealed record TaskAcceptRequest(int? ExpectedRoundNo = null);
