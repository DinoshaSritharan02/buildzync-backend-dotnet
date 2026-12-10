using BuildZync.Domain.Modules.Commercial;

namespace BuildZync.Domain.Modules.Shared;

public sealed record ClaimRetentionBreakdown(
    long GrossAmountMinorUnits,
    decimal RetentionPct,
    long RetentionHoldbackMinorUnits,
    long NetPayableMinorUnits);

public sealed record ProjectRetentionSummary(
    decimal RetentionPct,
    int DefectLiabilityMonths,
    long TotalRetentionHeldMinorUnits,
    long TotalRetentionReleasedMinorUnits,
    long RetentionOutstandingMinorUnits,
    DateTimeOffset? DlpReleaseEligibleAt);

/// <summary>
/// CIDA 5% Retention &amp; 12-month Defect Liability Period (DLP) ledger calculator.
/// </summary>
public static class RetentionPolicyCalculator
{
    public const decimal DefaultRetentionPct = 5.00m;
    public const int DefaultDefectLiabilityMonths = 12;

    public static ClaimRetentionBreakdown ComputeClaimBreakdown(
        string? claimType,
        long totalClaimedMinorUnits,
        decimal projectRetentionPct)
    {
        var gross = Math.Max(0L, totalClaimedMinorUnits);
        if (string.Equals(claimType, "RetentionRelease", StringComparison.OrdinalIgnoreCase)
            || string.Equals(claimType, "MaterialAdvance", StringComparison.OrdinalIgnoreCase))
        {
            return new ClaimRetentionBreakdown(gross, 0m, 0L, gross);
        }

        var effectivePct = Math.Clamp(projectRetentionPct, 0m, 25m);
        var holdback = (long)Math.Round(gross * (effectivePct / 100m), MidpointRounding.AwayFromZero);
        var netPayable = Math.Max(0L, gross - holdback);
        return new ClaimRetentionBreakdown(gross, effectivePct, holdback, netPayable);
    }

    public static ProjectRetentionSummary SummarizeProject(
        decimal projectRetentionPct,
        int defectLiabilityMonths,
        IReadOnlyCollection<MilestoneClaim> claims,
        DateTimeOffset? handoverAcceptedAt)
    {
        var held = 0L;
        var released = 0L;

        foreach (var c in claims)
        {
            if (string.Equals(c.Status, "Draft", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Status, "Rejected", StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (string.Equals(c.ClaimType, "RetentionRelease", StringComparison.OrdinalIgnoreCase))
            {
                released += Math.Max(0L, c.TotalClaimedMinorUnits);
            }
            else
            {
                held += ComputeClaimBreakdown(c.ClaimType, c.TotalClaimedMinorUnits, projectRetentionPct).RetentionHoldbackMinorUnits;
            }
        }

        var outstanding = Math.Max(0L, held - released);
        var dlpMonths = defectLiabilityMonths > 0 ? defectLiabilityMonths : DefaultDefectLiabilityMonths;
        DateTimeOffset? eligibleAt = handoverAcceptedAt?.AddMonths(dlpMonths);

        return new ProjectRetentionSummary(
            Math.Clamp(projectRetentionPct, 0m, 25m),
            dlpMonths,
            held,
            released,
            outstanding,
            eligibleAt);
    }
}
