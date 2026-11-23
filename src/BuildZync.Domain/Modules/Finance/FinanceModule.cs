namespace BuildZync.Domain.Modules.Finance;

/// <summary>
/// Claims and external payment evidence only — no in-app money transfer (M6).
/// M6-08: <see cref="ClaimService"/> — eligible amounts, no duplicate sources, Owner approve/reject, claim versioning.
/// M6-09: <see cref="PaymentProofService"/> — Owner remittance proof, partials, PM receipt attestation, reconcile (Proof ≠ receipt).
/// </summary>
public static class FinanceModule
{
    public const string Name = "Finance";
    public const string OwnerDeveloper = "Dev2";
}
