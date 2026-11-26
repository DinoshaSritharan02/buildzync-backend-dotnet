namespace BuildZync.Contracts.Modules.PlanningQuality;

/// <summary>Accept a pending SiteSupervisor invitation (M4-03). Caller becomes AcceptedUserId.</summary>
public sealed record StaffInviteAcceptRequest(Guid? ExpectedInvitationId = null);
