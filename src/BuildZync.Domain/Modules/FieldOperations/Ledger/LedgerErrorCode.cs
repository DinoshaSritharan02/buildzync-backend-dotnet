namespace BuildZync.Domain.Modules.FieldOperations;

public static class LedgerErrorCode
{
    public const string ValidationFailed = "LEDGER_VALIDATION_FAILED";
    public const string TotalsMismatch = "LEDGER_TOTALS_MISMATCH";
    public const string MissingLabourRate = "LEDGER_MISSING_LABOUR_RATE";
    public const string WorkerAccountDenied = "LEDGER_WORKER_ACCOUNT_DENIED";
    public const string ActorNotInScope = "LEDGER_ACTOR_NOT_IN_SCOPE";
}
