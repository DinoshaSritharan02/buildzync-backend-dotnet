using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Domain.Tests;

/// <summary>M4-02 — task assignment, transitions, progress, stale revision, audit (Auth-independent).</summary>
public class TaskLifecycleServiceTests
{
    private static readonly Guid TaskId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
    private static readonly Guid ProjectId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
    private static readonly Guid MilestoneId = Guid.Parse("cccccccc-cccc-4ccc-8ccc-cccccccccccc");
    private static readonly Guid ActorId = Guid.Parse("dddddddd-dddd-4ddd-8ddd-dddddddddddd");
    private static readonly Guid AssigneeId = Guid.Parse("eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Assign_Then_Start_Emits_Audit_And_Bumps_RowVersion()
    {
        var state = TaskExecutionState.CreateNew(TaskId, ProjectId, MilestoneId);

        var assigned = TaskAssignmentService.Assign(state, AssigneeId, ActorId, expectedRowVersion: 1, Now);
        Assert.True(assigned.IsSuccess);
        Assert.Equal(AssigneeId, assigned.Value!.State.AssignedToUserId);
        Assert.Equal(2, assigned.Value.State.RowVersion);
        Assert.Equal(TaskStateEventType.Assign, assigned.Value.AuditEvent.EventType);

        var started = TaskLifecycleService.Transition(
            assigned.Value.State,
            ProjectTaskStatus.InProgress,
            ActorId,
            expectedRowVersion: 2,
            Now);

        Assert.True(started.IsSuccess);
        Assert.Equal(ProjectTaskStatus.InProgress, started.Value!.State.Status);
        Assert.Equal(1, started.Value.State.CompletionPct);
        Assert.Equal(3, started.Value.State.RowVersion);
        Assert.Equal(ProjectTaskStatus.NotStarted, started.Value.AuditEvent.FromState);
        Assert.Equal(ProjectTaskStatus.InProgress, started.Value.AuditEvent.ToState);
    }

    [Fact]
    public void Transition_Without_Assignee_Is_Rejected()
    {
        var state = TaskExecutionState.CreateNew(TaskId, ProjectId, MilestoneId);

        var result = TaskLifecycleService.Transition(
            state,
            ProjectTaskStatus.InProgress,
            ActorId,
            expectedRowVersion: 1,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.AssignmentRequired, result.Error!.Code);
    }

    [Fact]
    public void Disallowed_Task_Transition_Is_Rejected()
    {
        var state = Assigned(ProjectTaskStatus.NotStarted, pct: 0);

        var result = TaskLifecycleService.Transition(
            state,
            ProjectTaskStatus.Completed,
            ActorId,
            expectedRowVersion: state.RowVersion,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.InvalidTransition, result.Error!.Code);
    }

    [Fact]
    public void Return_And_Reopen_Require_Reason()
    {
        var ready = Assigned(ProjectTaskStatus.ReadyForInspection, pct: 100, rowVersion: 5);

        var returned = TaskLifecycleService.Transition(
            ready,
            ProjectTaskStatus.InProgress,
            ActorId,
            expectedRowVersion: 5,
            Now,
            reason: null);

        Assert.False(returned.IsSuccess);
        Assert.Equal(ExecutionErrorCode.ReasonRequired, returned.Error!.Code);

        var completed = Assigned(ProjectTaskStatus.Completed, pct: 100, rowVersion: 6);
        var reopen = TaskLifecycleService.Transition(
            completed,
            ProjectTaskStatus.InProgress,
            ActorId,
            expectedRowVersion: 6,
            Now,
            reason: " ");

        Assert.False(reopen.IsSuccess);
        Assert.Equal(ExecutionErrorCode.ReasonRequired, reopen.Error!.Code);
    }

    [Fact]
    public void Happy_Path_Submit_Accept_Produces_Audit_Trail()
    {
        var inProgress = Assigned(ProjectTaskStatus.InProgress, pct: 40, rowVersion: 3);

        var submitted = TaskLifecycleService.Transition(
            inProgress,
            ProjectTaskStatus.ReadyForInspection,
            ActorId,
            expectedRowVersion: 3,
            Now);
        Assert.True(submitted.IsSuccess);
        Assert.Equal(TaskStateEventType.Submit, submitted.Value!.AuditEvent.EventType);
        Assert.Equal(100, submitted.Value.State.CompletionPct);

        var accepted = TaskLifecycleService.Transition(
            submitted.Value.State,
            ProjectTaskStatus.Completed,
            ActorId,
            expectedRowVersion: submitted.Value.State.RowVersion,
            Now);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(TaskStateEventType.Accept, accepted.Value!.AuditEvent.EventType);
        Assert.Equal(ProjectTaskStatus.Completed, accepted.Value.State.Status);
    }

    [Fact]
    public void Progress_Out_Of_Range_Is_Rejected()
    {
        var state = Assigned(ProjectTaskStatus.InProgress, pct: 10, rowVersion: 2);

        var result = TaskLifecycleService.UpdateProgress(
            state,
            completionPct: 150,
            ActorId,
            expectedRowVersion: 2,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.ProgressOutOfRange, result.Error!.Code);
    }

    [Fact]
    public void Identical_Progress_Update_Is_DoubleCount()
    {
        var state = Assigned(ProjectTaskStatus.InProgress, pct: 40, rowVersion: 2);

        var result = TaskLifecycleService.UpdateProgress(
            state,
            completionPct: 40,
            ActorId,
            expectedRowVersion: 2,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.DoubleCount, result.Error!.Code);
    }

    [Fact]
    public void Stale_RowVersion_Is_Rejected_On_Progress()
    {
        var state = Assigned(ProjectTaskStatus.InProgress, pct: 40, rowVersion: 4);

        var result = TaskLifecycleService.UpdateProgress(
            state,
            completionPct: 55,
            ActorId,
            expectedRowVersion: 3,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.StaleRevision, result.Error!.Code);
    }

    [Fact]
    public void Stale_RowVersion_Is_Rejected_On_Assign()
    {
        var state = TaskExecutionState.CreateNew(TaskId, ProjectId, MilestoneId);

        var result = TaskAssignmentService.Assign(
            state,
            AssigneeId,
            ActorId,
            expectedRowVersion: 99,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.StaleRevision, result.Error!.Code);
    }

    [Fact]
    public void Duplicate_Assign_Same_User_Is_Rejected()
    {
        var state = Assigned(ProjectTaskStatus.NotStarted, pct: 0, rowVersion: 2);

        var result = TaskAssignmentService.Assign(
            state,
            AssigneeId,
            ActorId,
            expectedRowVersion: 2,
            Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.AlreadyAssigned, result.Error!.Code);
    }

    private static TaskExecutionState Assigned(
        ProjectTaskStatus status,
        int pct,
        long rowVersion = 1) =>
        new(TaskId, ProjectId, MilestoneId, AssigneeId, status, pct, rowVersion);
}
