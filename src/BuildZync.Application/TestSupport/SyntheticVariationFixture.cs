using BuildZync.Domain.Modules.DecisionsVariations;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic variations for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticVariationFixture
{
    public static readonly Guid DraftVariationId =
        Guid.Parse("e1111111-1111-4111-8111-111111111111");

    public static readonly Guid PendingReviewVariationId =
        Guid.Parse("e2222222-2222-4222-8222-222222222222");

    public static IReadOnlyList<VariationRequest> SeedVariations { get; } =
    [
        new(
            DraftVariationId,
            SyntheticFixtureIds.ProjectId,
            "VAR-DRAFT-01",
            "Extra retaining wall",
            "Owner-requested retaining wall extension",
            CostImpactMinorUnits: 450_000_00L,
            TimeImpactDays: 5,
            VariationInitiatorRole.ContractorPm,
            SyntheticFixtureIds.ContractorPmUserId,
            VariationStatus.Draft,
            VariationPartyDecision.Pending,
            VariationPartyDecision.Pending,
            AppliedToContract: false,
            ApprovedAt: null,
            DecidedByOwnerUserId: null,
            RejectionReason: null,
            ProposalVersion: 0,
            RowVersion: 1,
            DateTimeOffset.Parse("2026-11-20T09:00:00Z"),
            Lines: []),
        new(
            PendingReviewVariationId,
            SyntheticFixtureIds.ProjectId,
            "VAR-PEND-01",
            "Window upgrade",
            "Upgrade ground-floor windows to aluminium",
            CostImpactMinorUnits: 1_200_000_00L,
            TimeImpactDays: 3,
            VariationInitiatorRole.ContractorPm,
            SyntheticFixtureIds.ContractorPmUserId,
            VariationStatus.PendingReview,
            VariationPartyDecision.Pending,
            VariationPartyDecision.Approved,
            AppliedToContract: false,
            ApprovedAt: null,
            DecidedByOwnerUserId: null,
            RejectionReason: null,
            ProposalVersion: 1,
            RowVersion: 2,
            DateTimeOffset.Parse("2026-11-21T09:00:00Z"),
            Lines:
            [
                new VariationLineItem(
                    Guid.Parse("e3333333-3333-4333-8333-333333333333"),
                    PendingReviewVariationId,
                    "WIN-ALU-01",
                    "Aluminium window frames (ground floor)",
                    Qty: 12m,
                    Unit: "nos",
                    UnitRateMinorUnits: 100_000_00m,
                    AmountMinorUnits: 1_200_000_00L,
                    DateTimeOffset.Parse("2026-11-21T09:00:00Z"))
            ])
    ];
}
