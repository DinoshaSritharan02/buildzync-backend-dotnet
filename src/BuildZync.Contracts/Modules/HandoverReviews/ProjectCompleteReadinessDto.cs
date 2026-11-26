namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>
/// Pre-flight COMPLETE gates (M8-04). Codes mirror POST /complete 409 shapes without mutating.
/// </summary>
public sealed record ProjectCompleteReadinessDto(
    Guid ProjectId,
    bool Ready,
    bool MilestonesAccepted,
    bool NoOpenIssues,
    bool FinanceCleared,
    IReadOnlyList<string> BlockingCodes,
    string? Detail);
