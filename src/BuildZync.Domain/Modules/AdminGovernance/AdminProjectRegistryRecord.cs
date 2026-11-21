using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Metadata-only Admin registry source row (M7-04).
/// Exact column allowlist remains OPEN_POLICY (BRD-O06); this record is the safe baseline
/// (project id, lifecycle, district, created-at) with no commercial/private payload.
/// </summary>
public sealed record AdminProjectRegistryRecord(
    Guid ProjectId,
    ProjectLifecycleStatus LifecycleStatus,
    string District,
    DateTimeOffset CreatedAtUtc);
