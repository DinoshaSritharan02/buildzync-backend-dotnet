using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Domain.Tests;

/// <summary>M5-03 — PM review/return/publish; Reviewed ≠ Published; stale version; re-review.</summary>
public class DailyReportReviewServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid SupervisorId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid PmId = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly DateOnly Today = new(2026, 11, 19);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void MarkReviewed_Does_Not_Publish()
    {
        var submitted = SubmittedReport();
        var reviewed = DailyReportReviewService.MarkReviewed(
            Pm(), submitted, submitted.RowVersion, Now).Value!;

        Assert.Equal(DailyReportStatus.Reviewed, reviewed.Report.Status);
        Assert.Null(reviewed.Report.PublishedAt);
        Assert.Null(reviewed.Report.PublishedByPmUserId);
        Assert.Equal(PmId, reviewed.Report.ReviewedByPmUserId);
        Assert.Equal(DailyReportReviewEventType.Reviewed, reviewed.AuditEvent.EventType);
    }

    [Fact]
    public void Publish_Requires_Reviewed_First()
    {
        var submitted = SubmittedReport();

        var blocked = DailyReportReviewService.Publish(
            Pm(), submitted, submitted.RowVersion, Now);

        Assert.False(blocked.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ReviewedNotPublished, blocked.Error!.Code);

        var reviewed = DailyReportReviewService.MarkReviewed(
            Pm(), submitted, submitted.RowVersion, Now).Value!.Report;

        var published = DailyReportReviewService.Publish(
            Pm(), reviewed, reviewed.RowVersion, Now.AddMinutes(1));

        Assert.True(published.IsSuccess);
        Assert.Equal(DailyReportStatus.Published, published.Value!.Report.Status);
        Assert.NotNull(published.Value.Report.PublishedAt);
    }

    [Fact]
    public void Stale_RowVersion_Is_Rejected()
    {
        var submitted = SubmittedReport();

        var result = DailyReportReviewService.BeginReview(
            Pm(), submitted, expectedRowVersion: submitted.RowVersion - 1, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.StaleReportVersion, result.Error!.Code);
    }

    [Fact]
    public void Return_Requires_Reason_Then_Correction_Can_Be_ReReviewed()
    {
        var submitted = SubmittedReport();
        var noReason = DailyReportReviewService.ReturnToSupervisor(
            Pm(), submitted, "  ", submitted.RowVersion, Now);
        Assert.False(noReason.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ReturnReasonRequired, noReason.Error!.Code);

        var returned = DailyReportReviewService.ReturnToSupervisor(
            Pm(), submitted, "Add delay notes", submitted.RowVersion, Now).Value!.Report;
        Assert.Equal(DailyReportStatus.Returned, returned.Status);

        var correction = DailyReportReviewService.OpenCorrectionDraft(
            Supervisor(), returned, Now.AddHours(1)).Value!;
        Assert.Equal(DailyReportStatus.Draft, correction.Status);
        Assert.Equal(returned.VersionNo + 1, correction.VersionNo);

        var filled = DailySiteReportService.UpdateDraft(
            Supervisor(), correction, "Works + delay notes", labourHeadcount: 0).Value!;
        var resubmitted = DailySiteReportService.Submit(
            Supervisor(), filled, Now.AddHours(2), [], requireHeadcountMatch: true).Value!;

        var begin = DailyReportReviewService.BeginReview(
            Pm(), resubmitted, resubmitted.RowVersion, Now.AddHours(3)).Value!.Report;
        var reviewed = DailyReportReviewService.MarkReviewed(
            Pm(), begin, begin.RowVersion, Now.AddHours(4)).Value!.Report;
        var published = DailyReportReviewService.Publish(
            Pm(), reviewed, reviewed.RowVersion, Now.AddHours(5));

        Assert.True(published.IsSuccess);
        Assert.Equal(DailyReportStatus.Published, published.Value!.Report.Status);
        Assert.Equal(2, published.Value.Report.VersionNo);
    }

    [Fact]
    public void Supervisor_Cannot_Publish()
    {
        var reviewed = SubmittedReport() with
        {
            Status = DailyReportStatus.Reviewed,
            ReviewedByPmUserId = PmId,
            ReviewedAt = Now
        };

        var result = DailyReportReviewService.Publish(
            Supervisor(), reviewed, reviewed.RowVersion, Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(FieldOperationsErrorCode.ActorNotInScope, result.Error!.Code);
    }

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

    private static DailySiteReport SubmittedReport()
    {
        var draft = DailySiteReportService.CreateDraft(
            Supervisor(), ProjectId, Today, WeatherCondition.SunnyClear, Now).Value!;
        var ready = DailySiteReportService.UpdateDraft(
            Supervisor(), draft, "Site works complete", labourHeadcount: 0).Value!;
        return DailySiteReportService.Submit(
            Supervisor(), ready, Now.AddMinutes(5), [], requireHeadcountMatch: true).Value!;
    }
}
