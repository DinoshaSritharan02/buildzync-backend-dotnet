using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic workforce + attendance for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticAttendanceFixture
{
    public static readonly Guid MasonMemberId =
        Guid.Parse("a1111111-1111-4111-8111-111111111111");

    public static readonly Guid CarpenterMemberId =
        Guid.Parse("a2222222-2222-4222-8222-222222222222");

    public static readonly Guid InactiveMemberId =
        Guid.Parse("a3333333-3333-4333-8333-333333333333");

    public static readonly DateOnly SeedMusterDate = new(2026, 11, 22);

    public static readonly Guid SeedAttendanceId =
        Guid.Parse("b1111111-1111-4111-8111-111111111111");

    public static IReadOnlyList<WorkforceMember> SeedMembers { get; } =
    [
        new(MasonMemberId, SyntheticFixtureIds.OrganisationId, "Kasun Perera", "Mason", IsActive: true),
        new(CarpenterMemberId, SyntheticFixtureIds.OrganisationId, "Nimal Silva", "Carpenter", IsActive: true),
        new(InactiveMemberId, SyntheticFixtureIds.OrganisationId, "Former Worker", "Helper", IsActive: false)
    ];

    public static IReadOnlyList<AttendanceRecord> SeedAttendance { get; } =
    [
        new(
            SeedAttendanceId,
            SyntheticFixtureIds.ProjectId,
            MasonMemberId,
            SeedMusterDate,
            ShiftType.Day,
            IsPresent: true,
            HoursWorked: 8m,
            SyntheticFixtureIds.SupervisorUserId,
            DateTimeOffset.Parse("2026-11-22T07:00:00Z"))
    ];

    public static IReadOnlyList<PrivateLabourRate> SeedLabourRates { get; } =
    [
        new(MasonMemberId, SyntheticFixtureIds.OrganisationId, DailyWageMinorUnits: 450_000_00L),
        new(CarpenterMemberId, SyntheticFixtureIds.OrganisationId, DailyWageMinorUnits: 500_000_00L)
    ];
}
