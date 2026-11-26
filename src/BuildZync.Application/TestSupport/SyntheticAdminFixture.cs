using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic Admin governance directory / registry seeds (Testing fixtures only).</summary>
public static class SyntheticAdminFixture
{
    public static readonly Guid PendingVerificationUserId =
        Guid.Parse("a7777777-7777-4777-8777-777777777771");

    public static readonly Guid SeedAnnouncementId =
        Guid.Parse("b7777777-7777-4777-8777-777777777771");

    public static readonly Guid SeedActiveAnnouncementId =
        Guid.Parse("b8888888-8888-4888-8888-888888888881");

    public static readonly Guid SeedSettingId =
        Guid.Parse("c7777777-7777-4777-8777-777777777771");

    public static readonly DateTimeOffset SeedCreatedAt =
        DateTimeOffset.Parse("2026-11-01T08:00:00Z");

    public const int PendingVerificationCases = 2;
    public const string ReportingPeriod = "30d";

    public static IReadOnlyList<PlatformUserAccount> SeedUsers { get; } =
    [
        new(
            SyntheticFixtureIds.OwnerUserId,
            ActorRole.ProjectOwner,
            PlatformAccountStatus.Active,
            OrganisationId: null,
            CompanyVerificationStatus: null,
            RowVersion: 1,
            SeedCreatedAt,
            SuspendedAt: null,
            SuspensionReason: null,
            ReactivatedAt: null),
        new(
            SyntheticFixtureIds.ContractorPmUserId,
            ActorRole.ContractorPm,
            PlatformAccountStatus.Active,
            SyntheticFixtureIds.OrganisationId,
            CompanyVerificationStatus.Verified,
            RowVersion: 1,
            SeedCreatedAt,
            SuspendedAt: null,
            SuspensionReason: null,
            ReactivatedAt: null),
        new(
            SyntheticFixtureIds.SupervisorUserId,
            ActorRole.SiteSupervisor,
            PlatformAccountStatus.Active,
            SyntheticFixtureIds.OrganisationId,
            CompanyVerificationStatus.Verified,
            RowVersion: 1,
            SeedCreatedAt,
            SuspendedAt: null,
            SuspensionReason: null,
            ReactivatedAt: null),
        new(
            PendingVerificationUserId,
            ActorRole.ContractorPm,
            PlatformAccountStatus.Pending,
            SyntheticFixtureIds.OrganisationId,
            CompanyVerificationStatus.PendingReview,
            RowVersion: 1,
            SeedCreatedAt,
            SuspendedAt: null,
            SuspensionReason: null,
            ReactivatedAt: null),
        new(
            SyntheticFixtureIds.AdminUserId,
            ActorRole.PlatformAdmin,
            PlatformAccountStatus.Active,
            OrganisationId: null,
            CompanyVerificationStatus: null,
            RowVersion: 1,
            SeedCreatedAt,
            SuspendedAt: null,
            SuspensionReason: null,
            ReactivatedAt: null)
    ];

    public static IReadOnlyList<PlatformOrganisationAccount> SeedOrganisations { get; } =
    [
        new(
            SyntheticFixtureIds.OrganisationId,
            "Colombo Build Co",
            OrganisationAccountStatus.Active,
            CompanyVerificationStatus.Verified,
            RowVersion: 1,
            SeedCreatedAt,
            SuspendedAt: null,
            SuspensionReason: null,
            ReactivatedAt: null)
    ];

    public static IReadOnlyList<AdminProjectRegistryRecord> SeedProjects { get; } =
    [
        new(
            SyntheticFixtureIds.ProjectId,
            ProjectLifecycleStatus.Active,
            "Colombo",
            SeedCreatedAt),
        new(
            Guid.Parse("d1111111-1111-4111-8111-111111111111"),
            ProjectLifecycleStatus.Tendering,
            "Galle",
            SeedCreatedAt.AddDays(2))
    ];

    public static IReadOnlyList<PlatformAnnouncement> SeedAnnouncements { get; } =
    [
        new(
            SeedAnnouncementId,
            "Scheduled maintenance",
            "Platform maintenance window this Sunday 02:00–04:00 SLST.",
            AnnouncementAudienceScope.AllEligibleUsers,
            AnnouncementStatus.Draft,
            PayloadVersion: 1,
            IsPayloadImmutable: false,
            SyntheticFixtureIds.AdminUserId,
            SeedCreatedAt,
            ValidatedByUserId: null,
            ValidatedAt: null,
            PublishedByUserId: null,
            PublishedAt: null,
            ModeratedByUserId: null,
            ModeratedAt: null,
            ModerationReason: null),
        new(
            SeedActiveAnnouncementId,
            "Active site notice",
            "Monsoon advisory: check scaffolding before work starts.",
            AnnouncementAudienceScope.AllEligibleUsers,
            AnnouncementStatus.Published,
            PayloadVersion: 1,
            IsPayloadImmutable: true,
            SyntheticFixtureIds.AdminUserId,
            SeedCreatedAt,
            ValidatedByUserId: SyntheticFixtureIds.AdminUserId,
            ValidatedAt: SeedCreatedAt.AddHours(1),
            PublishedByUserId: SyntheticFixtureIds.AdminUserId,
            PublishedAt: SeedCreatedAt.AddHours(2),
            ModeratedByUserId: null,
            ModeratedAt: null,
            ModerationReason: null)
    ];

    public static IReadOnlyList<AdminOperationalSetting> SeedSettings { get; } =
    [
        new(
            SeedSettingId,
            "supportContactEmail",
            AdminSettingKind.OperationalToggle,
            "support@buildzync.example",
            RowVersion: 1,
            PolicyVersion: 1,
            IsActive: true,
            SyntheticFixtureIds.AdminUserId,
            SeedCreatedAt,
            SyntheticFixtureIds.AdminUserId,
            SeedCreatedAt)
    ];
}
