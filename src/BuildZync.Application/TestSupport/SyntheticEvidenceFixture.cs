using BuildZync.Application.Features.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic evidence rows for Owner published projection HTTP tests.</summary>
public static class SyntheticEvidenceFixture
{
    public static readonly Guid PublishedEvidenceId =
        Guid.Parse("d1111111-1111-4111-8111-111111111111");

    public static readonly Guid DraftEvidenceId =
        Guid.Parse("d2222222-2222-4222-8222-222222222222");

    public static readonly Guid PublishedFileAssetId =
        Guid.Parse("d3333333-3333-4333-8333-333333333333");

    public static IReadOnlyList<OwnerEvidenceSource> AllEvidence { get; } =
    [
        new(
            PublishedEvidenceId,
            SyntheticPlanningFixture.FoundationColumnTaskId,
            SyntheticFixtureIds.ProjectId,
            PublishedFileAssetId,
            ObjectKey: "private/projects/colombo/evidence/v1.jpg",
            EvidenceReviewState.Published,
            EvidenceVersion: 1,
            PublishedAt: DateTimeOffset.Parse("2026-11-20T18:30:00Z"),
            InternalCaptureCostMinorUnits: 15000),
        new(
            DraftEvidenceId,
            SyntheticPlanningFixture.FoundationSlabTaskId,
            SyntheticFixtureIds.ProjectId,
            Guid.Parse("d4444444-4444-4444-8444-444444444444"),
            ObjectKey: "private/projects/colombo/evidence/draft.jpg",
            EvidenceReviewState.Submitted,
            EvidenceVersion: 1,
            PublishedAt: null,
            InternalCaptureCostMinorUnits: 9000)
    ];
}
