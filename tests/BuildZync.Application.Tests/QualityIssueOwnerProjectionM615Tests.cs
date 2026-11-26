using BuildZync.Application.Features.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Application.Tests;

/// <summary>
/// M6-15 — Owner projections stay published-only while quality issues reference evidence (M5-04 reuse).
/// </summary>
public class QualityIssueOwnerProjectionM615Tests
{
    private static readonly Guid ProjectId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid TaskId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid OwnerId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-25T12:00:00Z");

    private readonly OwnerPublishedProjectionPolicy _policy = new();

    [Fact]
    public void Unpublished_Correction_Evidence_Hidden_Even_When_Issue_Is_Open()
    {
        var openIssue = TaskQualityIssueState.Healthy(TaskId, ProjectId, Guid.NewGuid()) with
        {
            IssueStatus = OwnerIssueStatus.Rectifying,
            RoundNo = 1,
            RectificationEvidenceRepublished = false,
            LatestIssueNote = "Open defect"
        };

        Assert.True(openIssue.IsOpen);

        var draft = new OwnerEvidenceSource(
            Guid.NewGuid(),
            TaskId,
            ProjectId,
            Guid.NewGuid(),
            ObjectKey: "private/never-expose",
            EvidenceReviewState.Submitted,
            EvidenceVersion: 2,
            PublishedAt: null,
            InternalCaptureCostMinorUnits: 999);

        var projected = _policy.ProjectEvidence(Owner(), draft);
        Assert.Null(projected);
    }

    [Fact]
    public void Published_Correction_Evidence_Visible_After_Pm_Republish()
    {
        var published = new OwnerEvidenceSource(
            Guid.NewGuid(),
            TaskId,
            ProjectId,
            Guid.NewGuid(),
            ObjectKey: "private/never-expose",
            EvidenceReviewState.Published,
            EvidenceVersion: 2,
            PublishedAt: Now,
            InternalCaptureCostMinorUnits: 999);

        var projected = _policy.ProjectEvidence(Owner(), published);
        Assert.NotNull(projected);
        Assert.Equal(published.EvidenceId, projected!.EvidenceId);
        Assert.Null(typeof(Contracts.Modules.FieldOperations.OwnerPublishedEvidenceDto)
            .GetProperty("ObjectKey"));
    }

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);
}
