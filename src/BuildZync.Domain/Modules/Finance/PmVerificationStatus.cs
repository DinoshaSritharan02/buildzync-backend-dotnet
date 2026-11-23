namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// DB v3.2 T34 <c>pm_verification_status</c>.
/// Bank-slip proof alone is never settlement — PM must attest receipt separately.
/// </summary>
public enum PmVerificationStatus
{
    PendingPm = 0,
    VerifiedReceived = 1,
    Disputed = 2
}
