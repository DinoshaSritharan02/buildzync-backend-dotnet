namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Create or update an Admin operational setting (M7-06). Exact row version on update.</summary>
public sealed record AdminSettingUpsertRequest(
    string SettingKey,
    string Kind,
    string ValueText,
    long? ExpectedRowVersion = null);
