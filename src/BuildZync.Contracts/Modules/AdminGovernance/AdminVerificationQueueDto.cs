namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Metadata-only verification queue summary (M7-04). Case evidence payloads stay out of Admin default scope.
/// </summary>
public sealed record AdminVerificationQueueDto(
    int PendingVerificationCases,
    string ReportingPeriod);
