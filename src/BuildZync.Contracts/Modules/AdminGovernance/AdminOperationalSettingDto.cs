namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Versioned Admin operational setting projection (M7-06).
/// No privilege escalation fields; Supplier Portal toggles excluded.
/// </summary>
public sealed record AdminOperationalSettingDto(
    Guid SettingId,
    string SettingKey,
    string Kind,
    string ValueText,
    long RowVersion,
    int PolicyVersion,
    bool IsActive,
    DateTimeOffset UpdatedAtUtc);
