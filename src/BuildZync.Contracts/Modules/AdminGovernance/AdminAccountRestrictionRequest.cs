namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Admin suspend/reactivate account mutation (M7-03). Reason required.</summary>
public sealed record AdminAccountRestrictionRequest(
    string Reason,
    long ExpectedRowVersion);
