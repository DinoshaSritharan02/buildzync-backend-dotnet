namespace BuildZync.Domain.Modules.Finance;

public static class FinanceErrorCode
{
    public const string ValidationFailed = "FIN_VALIDATION_FAILED";
    public const string ActorNotInScope = "FIN_ACTOR_NOT_IN_SCOPE";
    public const string InvalidState = "FIN_INVALID_STATE";
    public const string IneligibleAmount = "FIN_INELIGIBLE_AMOUNT";
    public const string DuplicateClaimSource = "FIN_DUPLICATE_CLAIM_SOURCE";
    public const string TotalsMismatch = "FIN_TOTALS_MISMATCH";
    public const string StaleVersion = "FIN_STALE_VERSION";
    public const string RejectionReasonRequired = "FIN_REJECTION_REASON_REQUIRED";
    public const string MoneyTransferDenied = "FIN_MONEY_TRANSFER_DENIED";
    public const string ProofNotReceipt = "FIN_PROOF_NOT_RECEIPT";
    public const string DuplicatePaymentRef = "FIN_DUPLICATE_PAYMENT_REF";
    public const string OverClaimAllocation = "FIN_OVER_CLAIM_ALLOCATION";
    public const string PublicUrlForbidden = "FIN_PUBLIC_URL_FORBIDDEN";
}
