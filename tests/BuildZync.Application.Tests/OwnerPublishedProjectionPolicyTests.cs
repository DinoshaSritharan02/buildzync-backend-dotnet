using BuildZync.Application.Features.FieldOperations;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;
using BuildZync.Domain.Modules.FieldOperations.Media;

namespace BuildZync.Application.Tests;

/// <summary>M5-04 — Owner published-only projections; unpublished never appear; no PM-internal fields.</summary>
public class OwnerPublishedProjectionPolicyTests
{
    private readonly OwnerPublishedProjectionPolicy _policy = new();

    [Fact]
    public void Unpublished_Task_Never_Appears()
    {
        var owner = ActiveProjectSyntheticFixture.Owner();
        var unpublished = TaskSource(published: false);
        var published = TaskSource(published: true) with
        {
            TaskId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb")
        };

        var list = _policy.ProjectTasks(owner, [unpublished, published]);

        Assert.Single(list);
        Assert.Equal(published.TaskId, list[0].TaskId);
        Assert.Null(_policy.ProjectTask(owner, unpublished));
    }

    [Fact]
    public void Unpublished_Progress_And_Evidence_Never_Appear()
    {
        var owner = ActiveProjectSyntheticFixture.Owner();

        var progress = _policy.ProjectProgress(owner, new OwnerProgressSource(
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            InternalReportedProgressPercent: 55,
            PublishedProgressPercent: 40,
            AsOfDate: new DateOnly(2026, 11, 19),
            PublishedToOwner: false,
            InternalCostToDateMinorUnits: 9_000_000));
        Assert.Null(progress);

        var evidence = _policy.ProjectEvidence(owner, EvidenceSource(EvidenceReviewState.Submitted));
        Assert.Null(evidence);

        var publishedEvidence = _policy.ProjectEvidence(
            owner, EvidenceSource(EvidenceReviewState.Published, publishedAt: DateTimeOffset.UtcNow));
        Assert.NotNull(publishedEvidence);
        Assert.Equal(EvidenceSource(EvidenceReviewState.Published).FileAssetId, publishedEvidence!.FileAssetId);
    }

    [Fact]
    public void Unpublished_Daily_Report_Never_Appears()
    {
        var owner = ActiveProjectSyntheticFixture.Owner();
        var draft = new OwnerDailyReportSource(
            Guid.NewGuid(),
            SyntheticFixtureIds.ProjectId,
            new DateOnly(2026, 11, 19),
            "Works",
            4,
            DailyReportStatus.Submitted,
            PublishedAt: null,
            PmInternalNotes: "margin check");

        Assert.Null(_policy.ProjectDailyReport(owner, draft));

        var published = draft with
        {
            Status = DailyReportStatus.Published,
            PublishedAt = DateTimeOffset.UtcNow
        };
        var dto = _policy.ProjectDailyReport(owner, published);
        Assert.NotNull(dto);
        Assert.Equal("Works", dto!.SummaryOfWork);
    }

    [Fact]
    public void Owner_Dtos_Have_No_Pm_Internal_Field_Leakage()
    {
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedTaskDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedProgressDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedEvidenceDto)));
        Assert.Empty(_policy.DetectPrivateFieldLeakage(typeof(OwnerPublishedDailyReportDto)));
    }

    [Fact]
    public void Owner_Projection_Does_Not_Expose_Internal_Progress_Or_ObjectKey()
    {
        var owner = ActiveProjectSyntheticFixture.Owner();
        var progress = _policy.ProjectProgress(owner, new OwnerProgressSource(
            SyntheticFixtureIds.ProjectId,
            null,
            InternalReportedProgressPercent: 90,
            PublishedProgressPercent: 38,
            AsOfDate: new DateOnly(2026, 11, 19),
            PublishedToOwner: true,
            InternalCostToDateMinorUnits: 1_000_000))!;

        Assert.Equal(38, progress.PublishedProgressPercent);

        var evidence = _policy.ProjectEvidence(
            owner, EvidenceSource(EvidenceReviewState.Published, publishedAt: DateTimeOffset.UtcNow))!;

        Assert.DoesNotContain(
            typeof(OwnerPublishedEvidenceDto).GetProperties(),
            p => p.Name.Contains("ObjectKey", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(evidence.FileAssetId, EvidenceSource(EvidenceReviewState.Published).FileAssetId);
    }

    [Fact]
    public void Non_Owner_Cannot_Use_Projection()
    {
        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectTask(ActiveProjectSyntheticFixture.ContractorPm(), TaskSource(true)));
    }

    [Fact]
    public void Unassigned_Owner_Cannot_Use_Projection()
    {
        var stranger = new ActorContext(
            Guid.NewGuid(), ActorRole.ProjectOwner, null, AssignedProjectIds: [], false);

        Assert.Throws<UnauthorizedAccessException>(() =>
            _policy.ProjectTask(stranger, TaskSource(true)));
    }

    private static OwnerTaskSource TaskSource(bool published) =>
        new(
            Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.FoundationMilestoneId,
            "Excavate footing",
            "InProgress",
            40,
            published,
            InternalLabourRateMinorUnits: 250_000,
            InternalCostMinorUnits: 1_500_000,
            WageTotalMinorUnits: 900_000);

    private static OwnerEvidenceSource EvidenceSource(
        EvidenceReviewState state,
        DateTimeOffset? publishedAt = null) =>
        new(
            Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc"),
            Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            SyntheticFixtureIds.ProjectId,
            Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd"),
            ObjectKey: "org/proj/secret.jpg",
            state,
            EvidenceVersion: 1,
            publishedAt,
            InternalCaptureCostMinorUnits: 5000);
}
