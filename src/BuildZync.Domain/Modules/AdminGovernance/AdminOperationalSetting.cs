namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Versioned Admin operational setting / public policy record (M7-06).
/// Edits require exact <see cref="RowVersion"/>; history is auditable.
/// </summary>
public sealed record AdminOperationalSetting(
    Guid Id,
    string SettingKey,
    AdminSettingKind Kind,
    string ValueText,
    long RowVersion,
    int PolicyVersion,
    bool IsActive,
    Guid CreatedByUserId,
    DateTimeOffset CreatedAt,
    Guid UpdatedByUserId,
    DateTimeOffset UpdatedAt);
