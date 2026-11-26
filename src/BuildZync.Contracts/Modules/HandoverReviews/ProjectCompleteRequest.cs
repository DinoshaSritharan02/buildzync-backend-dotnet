namespace BuildZync.Contracts.Modules.HandoverReviews;

/// <summary>PM/Owner drives project COMPLETE after Owner-accepted handover (M8-04).</summary>
public sealed record ProjectCompleteRequest(
    Guid HandoverId,
    bool FinalPaymentCleared = true);
