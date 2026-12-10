namespace BuildZync.Contracts.Modules.Finance;

/// <summary>PM attests received funds against an Owner remittance proof.</summary>
public sealed record VerifyRemittanceRequest(
    Guid PaymentRecordId,
    long ReceivedAmountMinorUnits,
    string? Notes = null);
