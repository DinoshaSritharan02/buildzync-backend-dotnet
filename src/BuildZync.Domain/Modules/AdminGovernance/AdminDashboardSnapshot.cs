namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Metadata-only Admin dashboard aggregates (M7-04).
/// No private quotes, wages, Vault, chat or financial detail.
/// </summary>
public sealed record AdminDashboardSnapshot(
    int TotalNonAdminUsers,
    int ProjectPortfolioCount,
    int PendingVerificationCases,
    string ReportingPeriod,
    IReadOnlyDictionary<string, int> LifecycleCounts);
