namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Metadata-only Admin dashboard projection (M7). Must exclude private finance,
/// Contractor Vault, unpublished evidence, bank slips and Owner contacts by default.
/// </summary>
public sealed record AdminDashboardMetadataDto(
    int TotalNonAdminUsers,
    int ProjectPortfolioCount,
    int PendingVerificationCases,
    string ReportingPeriod);
