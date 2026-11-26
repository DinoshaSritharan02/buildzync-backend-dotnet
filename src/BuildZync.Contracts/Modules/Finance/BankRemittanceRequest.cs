namespace BuildZync.Contracts.Modules.Finance;

/// <summary>Owner bank-slip remittance proof (proof ≠ PM receipt).</summary>
public sealed record BankRemittanceRequest(
    string PaymentRef,
    string PaymentMethod,
    string BankName,
    long AmountPaidMinorUnits,
    DateOnly PaymentDate,
    string? SlipObjectKey = null);
