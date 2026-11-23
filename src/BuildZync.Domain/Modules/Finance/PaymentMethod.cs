namespace BuildZync.Domain.Modules.Finance;

/// <summary>DB v3.2 T34 <c>external_payment_records.payment_method</c>.</summary>
public enum PaymentMethod
{
    BankTransfer = 0,
    CashDeposit = 1,
    Cheque = 2,
    OnlineBanking = 3
}
