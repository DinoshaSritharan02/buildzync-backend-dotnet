namespace BuildZync.Contracts.Modules.Finance;

/// <summary>PM disputes a PendingPm bank-slip proof (M6-09). Notes required; proof ≠ receipt.</summary>
public sealed record DisputeRemittanceRequest(
    Guid PaymentRecordId,
    string DisputeNotes);
