using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Communications;
using BuildZync.Domain.Modules.FieldOperations.Media;
using BuildZync.Domain.Modules.PlanningQuality.Quality;

namespace BuildZync.Domain.Tests;

/// <summary>
/// M6-15 — task-linked quality issue evidence/notification references.
/// Reuses M5-05 lifecycle; no standalone snag product.
/// </summary>
public class TaskQualityIssueM615Tests
{
    private static readonly Guid ProjectA = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid ProjectB = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid MilestoneId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly Guid TaskId = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
    private static readonly Guid RectifyTaskId = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");
    private static readonly Guid OwnerId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid PmId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid SupervisorId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid WrongProjectUser = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-25T10:00:00Z");

    [Fact]
    public void QI01_Bind_Valid_Task_Creates_Task_Linked_Issue_State()
    {
        var bound = TaskQualityIssueService.BindToExistingTask(
            TaskId, ProjectA, MilestoneId, knownTaskProjectId: ProjectA).Value!;

        Assert.Equal(TaskId, bound.TaskId);
        Assert.Equal(ProjectA, bound.ProjectId);
        Assert.Equal(OwnerIssueStatus.None, bound.IssueStatus);
    }

    [Fact]
    public void QI02_Missing_Task_Is_Rejected()
    {
        var missing = TaskQualityIssueService.BindToExistingTask(
            TaskId, ProjectA, MilestoneId, knownTaskProjectId: null);

        Assert.False(missing.IsSuccess);
        Assert.Equal(QualityErrorCode.TaskNotFound, missing.Error!.Code);
    }

    [Fact]
    public void QI03_Task_From_Other_Project_Is_Rejected()
    {
        var cross = TaskQualityIssueService.BindToExistingTask(
            TaskId, ProjectA, MilestoneId, knownTaskProjectId: ProjectB);

        Assert.False(cross.IsSuccess);
        Assert.Equal(QualityErrorCode.CrossProjectTaskDenied, cross.Error!.Code);
    }

    [Fact]
    public void QI04_Attach_Valid_Published_Evidence_On_Flag()
    {
        var task = HealthyPublished();
        var evidence = PublishedEvidence(TaskId, ProjectA, version: 1);
        var flagged = TaskQualityIssueService.FlagIssue(
            Owner(), task, "Honeycomb", Now, inspectedEvidence: evidence).Value!;

        Assert.Equal(evidence.FileAssetId, flagged.AuditEvent.EvidenceFileId);
        Assert.Equal(TaskId, flagged.AuditEvent.TaskId);
        Assert.Equal(ProjectA, flagged.AuditEvent.ProjectId);
    }

    [Fact]
    public void QI05_Cross_Project_Evidence_Is_Rejected()
    {
        var task = HealthyPublished();
        var foreign = PublishedEvidence(TaskId, ProjectB, version: 1);
        var result = TaskQualityIssueService.FlagIssue(
            Owner(), task, "Defect", Now, inspectedEvidence: foreign);

        Assert.False(result.IsSuccess);
        Assert.Equal(QualityErrorCode.CrossProjectEvidenceDenied, result.Error!.Code);
    }

    [Fact]
    public void QI06_Unpublished_Evidence_Cannot_Be_Owner_Inspection_Reference()
    {
        var task = HealthyPublished();
        var draft = SubmittedEvidence(TaskId, ProjectA, version: 1);
        var link = TaskQualityIssueEvidenceLinker.LinkForOwnerInspection(task, draft, Now);

        Assert.False(link.IsSuccess);
        Assert.Equal(QualityErrorCode.UnpublishedEvidenceDenied, link.Error!.Code);
    }

    [Fact]
    public void QI07_MarkRectified_Without_Republish_Keeps_Issue_Not_Owner_Ready()
    {
        var rectifying = ToRectifying();
        var correction = SubmittedEvidence(RectifyTaskId, ProjectA, version: 2);
        var rectified = TaskQualityIssueService.MarkRectified(
            Supervisor(), rectifying, null, Now.AddHours(1), correctiveEvidence: correction).Value!;

        Assert.False(rectified.State.RectificationEvidenceRepublished);
        Assert.Equal(OwnerIssueStatus.Rectifying, rectified.State.IssueStatus);
        Assert.Equal(correction.FileAssetId, rectified.AuditEvent.EvidenceFileId);

        var early = TaskQualityIssueService.OwnerAcceptResolution(Owner(), rectified.State, Now.AddHours(2));
        Assert.False(early.IsSuccess);
    }

    [Fact]
    public void QI08_Pm_Publish_Makes_Owner_Inspection_Eligible_And_Notifies()
    {
        var rectified = ToRectified();
        var republished = TaskQualityIssueService.RepublishForReinspection(
            Pm(), rectified, Now.AddHours(3), expectedRoundNo: rectified.RoundNo).Value!;

        Assert.True(republished.State.RectificationEvidenceRepublished);
        Assert.True(republished.State.PublishedToOwner);
        Assert.Equal(TaskDefectEventType.Republished, republished.AuditEvent.EventType);

        var members = ProjectMembers();
        var queued = QualityIssueNotificationService.EnqueueForIssueEvent(
            republished.AuditEvent, members, [], Now.AddHours(3)).Value!;

        Assert.Contains(queued, e => e.RecipientUserId == OwnerId);
        Assert.DoesNotContain(queued, e => e.RecipientUserId == PmId); // actor excluded
    }

    [Fact]
    public void QI09_Owner_Accept_Resolves_After_Republish()
    {
        var ready = ToRepublished();
        var resolved = TaskQualityIssueService.OwnerAcceptResolution(
            Owner(), ready, Now.AddHours(4), expectedRoundNo: ready.RoundNo).Value!;

        Assert.Equal(OwnerIssueStatus.Resolved, resolved.State.IssueStatus);
        Assert.True(resolved.State.OwnerAccepted);
    }

    [Fact]
    public void QI10_Pm_Cannot_Perform_Owner_Acceptance()
    {
        var ready = ToRepublished();
        var denied = TaskQualityIssueService.OwnerAcceptResolution(Pm(), ready, Now);

        Assert.False(denied.IsSuccess);
        Assert.Equal(QualityErrorCode.ActorNotInScope, denied.Error!.Code);
    }

    [Fact]
    public void QI11_Supervisor_Cannot_Perform_Pm_Publication()
    {
        var rectified = ToRectified();
        var denied = TaskQualityIssueService.RepublishForReinspection(Supervisor(), rectified, Now);

        Assert.False(denied.IsSuccess);
        Assert.Equal(QualityErrorCode.ActorNotInScope, denied.Error!.Code);
    }

    [Fact]
    public void QI12_Stale_Round_On_Owner_Accept_Is_Rejected()
    {
        var ready = ToRepublished();
        var stale = TaskQualityIssueService.OwnerAcceptResolution(
            Owner(), ready, Now, expectedRoundNo: ready.RoundNo - 1);

        Assert.False(stale.IsSuccess);
        Assert.Equal(QualityErrorCode.StaleIssueRevision, stale.Error!.Code);
    }

    [Fact]
    public void QI13_Duplicate_Event_Retry_Does_Not_Create_Duplicate_Outbox()
    {
        var flagged = TaskQualityIssueService.FlagIssue(
            Owner(), HealthyPublished(), "Defect", Now, eventId: Guid.Parse("99999999-9999-4999-8999-999999999999")).Value!;

        var members = ProjectMembers();
        var first = QualityIssueNotificationService.EnqueueForIssueEvent(
            flagged.AuditEvent, members, [], Now).Value!;
        Assert.NotEmpty(first);

        var second = QualityIssueNotificationService.EnqueueForIssueEvent(
            flagged.AuditEvent, members, first, Now.AddSeconds(1)).Value!;

        Assert.Empty(second); // duplicates skipped via outbox idempotency
    }

    [Fact]
    public void QI14_Wrong_Project_Actor_Cannot_Flag_Or_Read_Via_Scope()
    {
        var denied = TaskQualityIssueService.FlagIssue(
            WrongProjectOwner(), HealthyPublished(), "Nope", Now);

        Assert.False(denied.IsSuccess);
        Assert.Equal(QualityErrorCode.ActorNotInScope, denied.Error!.Code);
    }

    [Fact]
    public void QI15_Object_Key_Disclosure_On_Issue_Reference_Is_Denied()
    {
        var denied = TaskQualityIssueEvidenceLinker.RejectObjectKeyDisclosure("projects/a/private/key.jpg");
        Assert.False(denied.IsSuccess);
        Assert.Equal(QualityErrorCode.ObjectKeyDisclosureDenied, denied.Error!.Code);

        var evidence = PublishedEvidence(TaskId, ProjectA, 1);
        var link = TaskQualityIssueEvidenceLinker.LinkForOwnerInspection(
            HealthyPublished(), evidence, Now).Value!;

        Assert.Null(typeof(QualityIssueEvidenceReference).GetProperty("ObjectKey"));
        Assert.Equal(evidence.FileAssetId, link.FileAssetId);
    }

    [Fact]
    public void QI16_Historical_Evidence_Reference_Is_Not_Silently_Rewritten()
    {
        var original = TaskQualityIssueEvidenceLinker.LinkForOwnerInspection(
            HealthyPublished(), PublishedEvidence(TaskId, ProjectA, 1), Now).Value!;
        var later = original with { EvidenceVersion = 2 };

        var preserved = TaskQualityIssueEvidenceLinker.EnsureHistoricalReferencePreserved(original, later);
        Assert.False(preserved.IsSuccess);
    }

    [Fact]
    public void QI17_Owner_Reject_Reopen_Requires_Further_Rework_Not_Closed()
    {
        var ready = ToRepublished();
        var reopened = TaskQualityIssueService.OwnerReopen(
            Owner(), ready, "Still cracked", Now.AddHours(5), expectedRoundNo: ready.RoundNo).Value!;

        Assert.Equal(OwnerIssueStatus.Flagged, reopened.State.IssueStatus);
        Assert.False(reopened.State.OwnerAccepted);
        Assert.True(reopened.State.IsOpen);
    }

    [Fact]
    public void QI18_Owner_Accept_Does_Not_Auto_Complete_Milestone_With_Other_Blockers()
    {
        var accepted = ToRepublished();
        var resolved = TaskQualityIssueService.OwnerAcceptResolution(
            Owner(), accepted, Now, expectedRoundNo: accepted.RoundNo).Value!.State;

        var otherOpen = TaskQualityIssueState.Healthy(
            Guid.Parse("ffffffff-ffff-4fff-8fff-ffffffffffff"), ProjectA, MilestoneId) with
        {
            IssueStatus = OwnerIssueStatus.Flagged,
            RoundNo = 1,
            FlaggedAt = Now,
            LatestIssueNote = "Other defect"
        };

        var signOff = MilestoneSignOffSeparation.EnsureCanSignOffMilestone(
            MilestoneId, [resolved, otherOpen]);

        Assert.False(signOff.IsSuccess);
        Assert.Equal(QualityErrorCode.MilestoneSignOffSeparate, signOff.Error!.Code);
    }

    [Fact]
    public void QI19_Notification_Recipients_Are_Project_Scoped_Only()
    {
        var flagged = TaskQualityIssueService.FlagIssue(
            Owner(), HealthyPublished(), "Defect", Now).Value!;

        var mixedMembers = new List<(Guid UserId, Guid ProjectId)>
        {
            (PmId, ProjectA),
            (SupervisorId, ProjectA),
            (WrongProjectUser, ProjectB)
        };

        var queued = QualityIssueNotificationService.EnqueueForIssueEvent(
            flagged.AuditEvent, mixedMembers, [], Now).Value!;

        Assert.All(queued, e => Assert.Equal(ProjectA, e.ProjectId));
        Assert.DoesNotContain(queued, e => e.RecipientUserId == WrongProjectUser);
        Assert.DoesNotContain(queued, e => e.RecipientUserId == OwnerId); // actor excluded
    }

    [Fact]
    public void QI20_Rectified_Event_Does_Not_Emit_Published_Notification()
    {
        var rectified = TaskQualityIssueService.MarkRectified(
            Supervisor(), ToRectifying(), Guid.NewGuid(), Now).Value!;

        Assert.False(QualityIssueNotificationService.IsNotificationEligible(
            rectified.AuditEvent.EventType));

        var notEligible = QualityIssueNotificationService.EnqueueForIssueEvent(
            rectified.AuditEvent, ProjectMembers(), [], Now);

        Assert.False(notEligible.IsSuccess);
        Assert.Equal(QualityErrorCode.NotificationNotEligible, notEligible.Error!.Code);
    }

    [Fact]
    public void QI_Extra_Standalone_Snag_And_Ai_Auto_Accept_Remain_Denied()
    {
        Assert.Equal(
            QualityErrorCode.StandaloneSnagDenied,
            TaskQualityIssueService.RejectStandaloneSnagModule().Error!.Code);
        Assert.Equal(
            QualityErrorCode.AiAutoAcceptDenied,
            TaskQualityIssueService.RejectAiAutoAccept().Error!.Code);
    }

    [Fact]
    public void QI_Extra_Safe_Notification_Intent_Omits_Private_Fields()
    {
        var flagged = TaskQualityIssueService.FlagIssue(
            Owner(), HealthyPublished(), "Defect", Now).Value!;
        var intent = QualityIssueNotificationService.ToSafeIntent(
            flagged.AuditEvent, PmId, NotificationChannel.InApp);

        Assert.Equal(flagged.AuditEvent.Id, intent.DefectEventId);
        Assert.Null(typeof(QualityIssueNotificationIntent).GetProperty("ObjectKey"));
        Assert.Null(typeof(QualityIssueNotificationIntent).GetProperty("Wage"));
        Assert.DoesNotContain("ObjectKey", intent.GetType().GetProperties().Select(p => p.Name));
    }

    private static TaskQualityIssueState HealthyPublished() =>
        TaskQualityIssueState.Healthy(TaskId, ProjectA, MilestoneId, publishedToOwner: true);

    private static TaskQualityIssueState ToRectifying()
    {
        var flagged = TaskQualityIssueService.FlagIssue(
            Owner(), HealthyPublished(), "Defect", Now).Value!.State;
        return TaskQualityIssueService.AssignRectification(
            Pm(), flagged, RectifyTaskId, Now.AddMinutes(10)).Value!.State;
    }

    private static TaskQualityIssueState ToRectified()
    {
        var rectifying = ToRectifying();
        return TaskQualityIssueService.MarkRectified(
            Supervisor(), rectifying, Guid.NewGuid(), Now.AddHours(1)).Value!.State;
    }

    private static TaskQualityIssueState ToRepublished()
    {
        var rectified = ToRectified();
        return TaskQualityIssueService.RepublishForReinspection(
            Pm(), rectified, Now.AddHours(2), expectedRoundNo: rectified.RoundNo).Value!.State;
    }

    private static TaskEvidence PublishedEvidence(Guid taskId, Guid projectId, int version) =>
        new(
            Guid.NewGuid(),
            taskId,
            projectId,
            Guid.NewGuid(),
            SupervisorId,
            version,
            EvidenceReviewState.Published,
            Now.AddDays(-1),
            UploadIntentId: Guid.NewGuid(),
            PublishedByPmUserId: PmId,
            PublishedAt: Now.AddHours(-2));

    private static TaskEvidence SubmittedEvidence(Guid taskId, Guid projectId, int version) =>
        new(
            Guid.NewGuid(),
            taskId,
            projectId,
            Guid.NewGuid(),
            SupervisorId,
            version,
            EvidenceReviewState.Submitted,
            Now,
            UploadIntentId: Guid.NewGuid());

    private static IReadOnlyList<(Guid UserId, Guid ProjectId)> ProjectMembers() =>
    [
        (OwnerId, ProjectA),
        (PmId, ProjectA),
        (SupervisorId, ProjectA)
    ];

    private static ActorContext Owner() =>
        new(OwnerId, ActorRole.ProjectOwner, null, [ProjectA], false);

    private static ActorContext WrongProjectOwner() =>
        new(WrongProjectUser, ActorRole.ProjectOwner, null, [ProjectB], false);

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, Guid.NewGuid(), [ProjectA], false);

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, Guid.NewGuid(), [ProjectA], false);
}
