namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Owner reopens a re-published rectification during re-inspection.</summary>
public sealed record TaskIssueReopenRequest(
    string IssueNote,
    int? ExpectedRoundNo = null);
