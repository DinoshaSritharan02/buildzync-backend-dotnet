using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Staffing;

namespace BuildZync.Domain.Tests;

/// <summary>M4-03 — staff invite/assignment + Supervisor project scope (Auth-independent).</summary>
public class SupervisorProjectScopePolicyTests
{
    private static readonly Guid OrgId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid ProjectA = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid ProjectB = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid PmId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid SupervisorId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Invite_Accept_Then_Assign_Allows_Supervisor_Access()
    {
        var created = StaffInviteService.Create(
            OrgId, PmId, "sup@buildzync.test", "+94770000001", "Site Sup",
            StaffAssignedRole.SiteSupervisor, "token-hash", Now);
        Assert.True(created.IsSuccess);

        var accepted = StaffInviteService.Accept(created.Value!, SupervisorId, Now.AddHours(1));
        Assert.True(accepted.IsSuccess);
        Assert.Equal(StaffInviteStatus.Accepted, accepted.Value!.Status);

        var assigned = StaffAssignmentService.Assign(
            OrgId, SupervisorId, ProjectA, StaffAssignedRole.SiteSupervisor, PmId, Now,
            existingForUser: []);
        Assert.True(assigned.IsSuccess);

        var actor = SupervisorActor(assignedProjectIds: [ProjectA]);
        var access = SupervisorProjectScopePolicy.EnsureCanAccessProject(
            actor, ProjectA, [assigned.Value!], OrgId);

        Assert.True(access.IsSuccess);
    }

    [Fact]
    public void Unassigned_Supervisor_Is_Denied()
    {
        var actor = SupervisorActor(assignedProjectIds: []);

        var access = SupervisorProjectScopePolicy.EnsureCanAccessProject(
            actor, ProjectA, assignments: [], OrgId);

        Assert.False(access.IsSuccess);
        Assert.Equal(StaffingErrorCode.UnassignedSupervisor, access.Error!.Code);
    }

    [Fact]
    public void Supervisor_Assigned_To_Other_Project_Is_Denied_On_This_Project()
    {
        var other = LiveAssignment(ProjectB);
        var actor = SupervisorActor([ProjectB]);

        var access = SupervisorProjectScopePolicy.EnsureCanAccessProject(
            actor, ProjectA, [other], OrgId);

        Assert.False(access.IsSuccess);
        Assert.Equal(StaffingErrorCode.UnassignedSupervisor, access.Error!.Code);
    }

    [Fact]
    public void Revoked_Grant_Is_Rejected_Immediately()
    {
        var live = LiveAssignment(ProjectA);
        var revoked = StaffAssignmentService.Revoke(live, Now.AddMinutes(5));
        Assert.True(revoked.IsSuccess);
        Assert.False(revoked.Value!.IsLiveGrant);

        // Stale ActorContext still lists the project — authoritative assignments win.
        var actor = SupervisorActor(assignedProjectIds: [ProjectA]);
        var access = SupervisorProjectScopePolicy.EnsureCanAccessProject(
            actor, ProjectA, [revoked.Value], OrgId);

        Assert.False(access.IsSuccess);
        Assert.Equal(StaffingErrorCode.RevokedGrant, access.Error!.Code);
    }

    [Fact]
    public void Revoked_Invitation_Cannot_Be_Accepted()
    {
        var created = StaffInviteService.Create(
            OrgId, PmId, "sup@buildzync.test", "+94770000001", "Site Sup",
            StaffAssignedRole.SiteSupervisor, "token-hash", Now).Value!;

        var revoked = StaffInviteService.Revoke(created, Now.AddMinutes(1));
        Assert.True(revoked.IsSuccess);

        var accepted = StaffInviteService.Accept(revoked.Value!, SupervisorId, Now.AddMinutes(2));
        Assert.False(accepted.IsSuccess);
        Assert.Equal(StaffingErrorCode.InviteRevoked, accepted.Error!.Code);
    }

    [Fact]
    public void Expired_Invitation_Cannot_Be_Accepted()
    {
        var created = StaffInviteService.Create(
            OrgId, PmId, "sup@buildzync.test", "+94770000001", "Site Sup",
            StaffAssignedRole.SiteSupervisor, "token-hash", Now,
            ttl: TimeSpan.FromHours(1)).Value!;

        var accepted = StaffInviteService.Accept(
            created, SupervisorId, Now.AddHours(2));

        Assert.False(accepted.IsSuccess);
        Assert.Equal(StaffingErrorCode.InviteExpired, accepted.Error!.Code);
    }

    [Fact]
    public void Duplicate_Active_Assignment_Is_Rejected()
    {
        var first = StaffAssignmentService.Assign(
            OrgId, SupervisorId, ProjectA, StaffAssignedRole.SiteSupervisor, PmId, Now,
            existingForUser: []).Value!;

        var second = StaffAssignmentService.Assign(
            OrgId, SupervisorId, ProjectA, StaffAssignedRole.SiteSupervisor, PmId, Now.AddMinutes(1),
            existingForUser: [first]);

        Assert.False(second.IsSuccess);
        Assert.Equal(StaffingErrorCode.DuplicateActiveAssignment, second.Error!.Code);
    }

    [Fact]
    public void ActiveProjectIds_Drops_Revoked_Grants()
    {
        var live = LiveAssignment(ProjectA);
        var revoked = StaffAssignmentService.Revoke(live, Now).Value!;

        var ids = StaffAssignmentService.ActiveProjectIds(SupervisorId, [revoked]);

        Assert.Empty(ids);
    }

    [Fact]
    public void Reassign_After_Revoke_Is_Allowed()
    {
        var live = LiveAssignment(ProjectA);
        var revoked = StaffAssignmentService.Revoke(live, Now).Value!;

        var again = StaffAssignmentService.Assign(
            OrgId, SupervisorId, ProjectA, StaffAssignedRole.SiteSupervisor, PmId, Now.AddMinutes(10),
            existingForUser: [revoked]);

        Assert.True(again.IsSuccess);
        Assert.True(again.Value!.IsLiveGrant);
    }

    private static ActorContext SupervisorActor(IReadOnlyList<Guid> assignedProjectIds) =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgId, assignedProjectIds, MfaVerified: false);

    private static StaffAssignment LiveAssignment(Guid projectId) =>
        new(
            Guid.NewGuid(),
            OrgId,
            SupervisorId,
            projectId,
            StaffAssignedRole.SiteSupervisor,
            PmId,
            IsActive: true,
            AssignedAt: Now);
}
