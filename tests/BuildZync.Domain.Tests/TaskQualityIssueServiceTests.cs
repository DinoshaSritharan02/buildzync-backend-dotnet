using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Domain.Tests;

/// <summary>M5-05 — Flag Issue → rectify → re-publish → re-inspect; no snag module; Owner close only.</summary>
public class TaskQualityIssueServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid MilestoneId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid TaskId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid RectifyTaskId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid OwnerId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid PmId = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid SupervisorId = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Full_Owner_Path_Closes_Issue_After_Republish_Reinspection()
    {
        var task = TaskQualityIssueState.Healthy(TaskId, ProjectId, MilestoneId);
        var flagged = TaskQualityIssueService.FlagIssue(Owner(), task, "Honeycomb in slab", Now).Value!;
        Assert.Equal(OwnerIssueStatus.Flagged, flagged.State.IssueStatus);
        Assert.Equal(1, flagged.State.RoundNo);

        var assigned = TaskQualityIssueService.AssignRectification(
            Pm(), flagged.State, RectifyTaskId, Now.AddHours(1)).Value!;
        Assert.Equal(OwnerIssueStatus.Rectifying, assigned.State.IssueStatus);

        var rectified = TaskQualityIssueService.MarkRectified(
            Supervisor(), assigned.State, Guid.NewGuid(), Now.AddHours(2)).Value!;
        Assert.False(rectified.State.RectificationEvidenceRepublished);

        var earlyAccept = TaskQualityIssueService.OwnerAcceptResolution(
            Owner(), rectified.State, Now.AddHours(3));
        Assert.False(earlyAccept.IsSuccess);

        var republished = TaskQualityIssueService.RepublishForReinspection(
            Pm(), rectified.State, Now.AddHours(4)).Value!;
        Assert.True(republished.State.RectificationEvidenceRepublished);

        var resolved = TaskQualityIssueService.OwnerAcceptResolution(
            Owner(), republished.State, Now.AddHours(5)).Value!;

        Assert.Equal(OwnerIssueStatus.Resolved, resolved.State.IssueStatus);
        Assert.True(resolved.State.OwnerAccepted);
        Assert.Equal(TaskDefectEventType.Resolved, resolved.AuditEvent.EventType);
    }

    [Fact]
    public void Owner_Reopen_During_Reinspection_Restarts_Flag_Cycle()
    {
        var republished = ReadyForReinspection();
        var reopened = TaskQualityIssueService.OwnerReopen(
            Owner(), republished, "Still cracked", Now.AddDays(1)).Value!;

        Assert.Equal(OwnerIssueStatus.Flagged, reopened.State.IssueStatus);
        Assert.Equal(2, reopened.State.RoundNo);
        Assert.False(reopened.State.RectificationEvidenceRepublished);
    }

    [Fact]
    public void Unpublished_Task_Cannot_Be_Flagged()
    {
        var task = TaskQualityIssueState.Healthy(TaskId, ProjectId, MilestoneId, publishedToOwner: false);
        var result = TaskQualityIssueService.FlagIssue(Owner(), task, "Issue", Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(QualityErrorCode.TaskNotPublished, result.Error!.Code);
    }

    [Fact]
    public void Standalone_Snag_Module_Is_Denied()
    {
        var denied = TaskQualityIssueService.RejectStandaloneSnagModule();
        Assert.False(denied.IsSuccess);
        Assert.Equal(QualityErrorCode.StandaloneSnagDenied, denied.Error!.Code);
    }

    [Fact]
    public void Milestone_SignOff_Cannot_Close_Open_Issue()
    {
        var open = TaskQualityIssueService.FlagIssue(
            Owner(),
            TaskQualityIssueState.Healthy(TaskId, ProjectId, MilestoneId),
            "Defect",
            Now).Value!.State;

        var viaMilestone = TaskQualityIssueService.RejectCloseViaMilestoneSignOff(open);
        Assert.False(viaMilestone.IsSuccess);
        Assert.Equal(QualityErrorCode.CloseRequiresOwnerPath, viaMilestone.Error!.Code);

        var signOff = MilestoneSignOffSeparation.EnsureCanSignOffMilestone(MilestoneId, [open]);
        Assert.False(signOff.IsSuccess);
        Assert.Equal(QualityErrorCode.MilestoneSignOffSeparate, signOff.Error!.Code);
    }

    [Fact]
    public void Milestone_SignOff_Allowed_Only_When_All_Tasks_Accepted_And_No_Open_Issues()
    {
        var accepted = TaskQualityIssueState.Healthy(TaskId, ProjectId, MilestoneId) with
        {
            OwnerAccepted = true,
            IssueStatus = OwnerIssueStatus.Resolved
        };

        var ok = MilestoneSignOffSeparation.EnsureCanSignOffMilestone(MilestoneId, [accepted]);
        Assert.True(ok.IsSuccess);
    }

    [Fact]
    public void Issue_Events_Are_Always_Task_Linked()
    {
        var change = TaskQualityIssueService.FlagIssue(
            Owner(),
            TaskQualityIssueState.Healthy(TaskId, ProjectId, MilestoneId),
            "Surface void",
            Now).Value!;

        Assert.Equal(TaskId, change.AuditEvent.TaskId);
        Assert.Equal(ProjectId, change.AuditEvent.ProjectId);
        Assert.Null(typeof(TaskDefectEvent).GetProperty("SnagListId"));
    }

    private static TaskQualityIssueState ReadyForReinspection()
    {
        var flagged = TaskQualityIssueService.FlagIssue(
            Owner(), TaskQualityIssueState.Healthy(TaskId, ProjectId, MilestoneId), "Defect", Now).Value!.State;
        var assigned = TaskQualityIssueService.AssignRectification(
            Pm(), flagged, RectifyTaskId, Now.AddHours(1)).Value!.State;
        var rectified = TaskQualityIssueService.MarkRectified(
            Supervisor(), assigned, null, Now.AddHours(2)).Value!.State;
        return TaskQualityIssueService.RepublishForReinspection(
            Pm(), rectified, Now.AddHours(3)).Value!.State;
    }

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectId], false);

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, Guid.NewGuid(), [ProjectId], false);

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, Guid.NewGuid(), [ProjectId], false);
}
