namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>Owner accept or return of a published handover package.</summary>
public sealed record HandoverRespondRequest(
    string Decision,
    string? ReturnReason = null);
