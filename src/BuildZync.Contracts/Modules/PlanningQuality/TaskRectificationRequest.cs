namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>
/// Provisional Supervisor rectification submit (API v2.4 register).
/// Evidence file asset id only — never public photo URLs.
/// </summary>
public sealed record TaskRectificationRequest(
    string? Notes = null,
    Guid? EvidenceFileId = null);
