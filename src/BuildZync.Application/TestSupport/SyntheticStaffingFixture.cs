using BuildZync.Domain.Modules.Staffing;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic supervisor project grants for HTTP integration (Testing only).</summary>
public static class SyntheticStaffingFixture
{
    public static readonly Guid SeedSupervisorAssignmentId =
        Guid.Parse("e1111111-1111-4111-8111-111111111111");

    public static readonly Guid SeedPendingInviteId =
        Guid.Parse("e1222222-2222-4222-8222-222222222222");

    public static readonly DateTimeOffset SeedAssignedAt =
        DateTimeOffset.Parse("2026-11-01T06:00:00Z");

    public static readonly DateTimeOffset SeedInviteCreatedAt =
        DateTimeOffset.Parse("2026-11-02T06:00:00Z");

    /// <summary>Far-future expiry so accept ITs stay valid across calendar drift.</summary>
    public static readonly DateTimeOffset SeedInviteExpiresAt =
        DateTimeOffset.Parse("2030-01-01T00:00:00Z");

    public static IReadOnlyList<StaffAssignment> SeedAssignments { get; } =
    [
        new(
            SeedSupervisorAssignmentId,
            SyntheticFixtureIds.OrganisationId,
            SyntheticFixtureIds.SupervisorUserId,
            SyntheticFixtureIds.ProjectId,
            StaffAssignedRole.SiteSupervisor,
            SyntheticFixtureIds.ContractorPmUserId,
            IsActive: true,
            SeedAssignedAt)
    ];

    public static IReadOnlyList<StaffInvitation> SeedInvitations { get; } =
    [
        new(
            SeedPendingInviteId,
            SyntheticFixtureIds.OrganisationId,
            SyntheticFixtureIds.ContractorPmUserId,
            "new.supervisor@example.com",
            "+94770000099",
            "Pending Supervisor",
            StaffAssignedRole.SiteSupervisor,
            StaffInviteStatus.Pending,
            SeedInviteExpiresAt,
            SeedInviteCreatedAt,
            InviteTokenHash: "synthetic-invite-hash-pending")
    ];
}
