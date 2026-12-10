namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Deactivate a versioned Admin setting (M7-06).</summary>
public sealed record AdminSettingDeactivateRequest(long ExpectedRowVersion);
