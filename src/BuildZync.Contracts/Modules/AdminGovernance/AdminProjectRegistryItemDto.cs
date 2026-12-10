namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Privacy-minimised Admin project registry row. Forbidden commercial fields are
/// intentionally absent (OPEN_POLICY BRD-O06 for any future allowlist expansion).
/// </summary>
public sealed record AdminProjectRegistryItemDto(
    Guid ProjectId,
    string LifecycleStatus,
    string District,
    DateTimeOffset CreatedAtUtc);
