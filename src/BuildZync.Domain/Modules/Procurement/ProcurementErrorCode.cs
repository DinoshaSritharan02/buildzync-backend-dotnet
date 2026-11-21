namespace BuildZync.Domain.Modules.Procurement;

public static class ProcurementErrorCode
{
    public const string ActorNotInScope = "PROC_ACTOR_NOT_IN_SCOPE";
    public const string InvalidRequestState = "PROC_INVALID_REQUEST_STATE";
    public const string InvalidPoState = "PROC_INVALID_PO_STATE";
    public const string ValidationFailed = "PROC_VALIDATION_FAILED";
    public const string SupplierLoginDenied = "PROC_SUPPLIER_LOGIN_DENIED";
    public const string StaleRevision = "PROC_STALE_REVISION";
    public const string InvalidGrn = "PROC_INVALID_GRN";
    public const string QuantityException = "PROC_QUANTITY_EXCEPTION";
    public const string PmCannotAttestPhysical = "PROC_PM_CANNOT_ATTEST_PHYSICAL";
}
