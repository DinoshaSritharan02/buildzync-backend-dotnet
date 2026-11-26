namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>Withdraw a published/queued announcement (M7-05). Reason required; payload stays frozen.</summary>
public sealed record AdminAnnouncementWithdrawRequest(string Reason);
