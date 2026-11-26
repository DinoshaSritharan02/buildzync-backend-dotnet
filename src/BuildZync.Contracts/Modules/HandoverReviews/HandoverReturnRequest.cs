namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>Owner returns a SubmittedToOwner package (reason required).</summary>
public sealed record HandoverReturnRequest(string ReturnReason);
