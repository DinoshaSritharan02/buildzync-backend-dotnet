namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PM reviews a PendingPM material request (ApproveForQuote or Reject).</summary>
public sealed record MaterialRequestReviewRequest(
    string Decision,
    string? RejectionReason = null);
