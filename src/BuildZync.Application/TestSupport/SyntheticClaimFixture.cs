using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic claims for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticClaimFixture
{
    public static readonly Guid DraftClaimId =
        Guid.Parse("f1111111-1111-4111-8111-111111111111");

    public static readonly Guid SubmittedClaimId =
        Guid.Parse("f2222222-2222-4222-8222-222222222222");

    public static readonly Guid SubmittedLineId =
        Guid.Parse("f3333333-3333-4333-8333-333333333333");

    public static readonly Guid ApprovedClaimId =
        Guid.Parse("f4444444-4444-4444-8444-444444444444");

    public static readonly Guid ApprovedLineId =
        Guid.Parse("f5555555-5555-4555-8555-555555555555");

    public static readonly Guid EligibleMilestoneSourceId =
        SyntheticFixtureIds.FoundationMilestoneId;

    public static IReadOnlyList<MilestoneClaim> SeedClaims { get; } =
    [
        new(
            DraftClaimId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            "CLM-DRAFT-01",
            ClaimType.MilestoneStage,
            BaseAmountMinorUnits: 0,
            VariationAmountMinorUnits: 0,
            UnforeseenAmountMinorUnits: 0,
            TotalClaimedMinorUnits: 0,
            ClaimStatus.Draft,
            SubmittedAt: null,
            ApprovedAt: null,
            RejectionReason: null,
            SourceReferenceId: null,
            ApprovedByOwnerUserId: null,
            ClaimVersion: 1,
            RowVersion: 1,
            DateTimeOffset.Parse("2026-11-20T10:00:00Z"),
            Lines: []),
        new(
            SubmittedClaimId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            "CLM-SUB-01",
            ClaimType.MilestoneStage,
            BaseAmountMinorUnits: 5_000_000_00L,
            VariationAmountMinorUnits: 0,
            UnforeseenAmountMinorUnits: 0,
            TotalClaimedMinorUnits: 5_000_000_00L,
            ClaimStatus.Submitted,
            SubmittedAt: DateTimeOffset.Parse("2026-11-22T10:00:00Z"),
            ApprovedAt: null,
            RejectionReason: null,
            SourceReferenceId: null,
            ApprovedByOwnerUserId: null,
            ClaimVersion: 1,
            RowVersion: 2,
            DateTimeOffset.Parse("2026-11-21T10:00:00Z"),
            Lines:
            [
                new(
                    SubmittedLineId,
                    SubmittedClaimId,
                    ClaimLineSourceType.Milestone,
                    EligibleMilestoneSourceId,
                    "Foundation stage claim",
                    5_000_000_00L,
                    ClaimLineCategory.Base,
                    DateTimeOffset.Parse("2026-11-21T10:05:00Z"))
            ]),
        new(
            ApprovedClaimId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.SuperstructureMilestoneId,
            "CLM-APR-01",
            ClaimType.MilestoneStage,
            BaseAmountMinorUnits: 1_000_000_00L,
            VariationAmountMinorUnits: 0,
            UnforeseenAmountMinorUnits: 0,
            TotalClaimedMinorUnits: 1_000_000_00L,
            ClaimStatus.Approved,
            SubmittedAt: DateTimeOffset.Parse("2026-11-18T10:00:00Z"),
            ApprovedAt: DateTimeOffset.Parse("2026-11-19T10:00:00Z"),
            RejectionReason: null,
            SourceReferenceId: null,
            ApprovedByOwnerUserId: SyntheticFixtureIds.OwnerUserId,
            ClaimVersion: 1,
            RowVersion: 3,
            DateTimeOffset.Parse("2026-11-17T10:00:00Z"),
            Lines:
            [
                new(
                    ApprovedLineId,
                    ApprovedClaimId,
                    ClaimLineSourceType.Milestone,
                    SyntheticFixtureIds.SuperstructureMilestoneId,
                    "Superstructure advance claim",
                    1_000_000_00L,
                    ClaimLineCategory.Base,
                    DateTimeOffset.Parse("2026-11-17T10:05:00Z"))
            ])
    ];
}
