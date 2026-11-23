using BuildZync.Domain.Modules.PlanningQuality.Execution;

namespace BuildZync.Domain.Tests;

/// <summary>M4-02 — milestone state machine + progress aggregation.</summary>
public class MilestoneLifecycleServiceTests
{
    private static readonly Guid MilestoneId = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1");
    private static readonly Guid ProjectId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbb1");
    private static readonly Guid TaskA = Guid.Parse("cccccccc-cccc-4ccc-8ccc-ccccccccccc1");
    private static readonly Guid TaskB = Guid.Parse("cccccccc-cccc-4ccc-8ccc-ccccccccccc2");

    [Fact]
    public void Allowed_Milestone_Path_NotStarted_To_CompletedAccepted()
    {
        var state = MilestoneExecutionState.CreateNew(MilestoneId, ProjectId);

        var inProgress = MilestoneLifecycleService.Transition(
            state, MilestoneStatus.InProgress, expectedRowVersion: 1);
        Assert.True(inProgress.IsSuccess);

        var underReview = MilestoneLifecycleService.Transition(
            inProgress.Value!.State, MilestoneStatus.UnderReview, expectedRowVersion: 2);
        Assert.True(underReview.IsSuccess);

        var accepted = MilestoneLifecycleService.Transition(
            underReview.Value!.State, MilestoneStatus.CompletedAccepted, expectedRowVersion: 3);
        Assert.True(accepted.IsSuccess);
        Assert.Equal(MilestoneStatus.CompletedAccepted, accepted.Value!.State.Status);
        Assert.Equal(4, accepted.Value.State.RowVersion);
    }

    [Fact]
    public void Disallowed_Milestone_Transition_Is_Rejected()
    {
        var state = MilestoneExecutionState.CreateNew(MilestoneId, ProjectId);

        var result = MilestoneLifecycleService.Transition(
            state, MilestoneStatus.CompletedAccepted, expectedRowVersion: 1);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.InvalidTransition, result.Error!.Code);
    }

    [Fact]
    public void Locked_Milestone_Rejects_Transition()
    {
        var state = new MilestoneExecutionState(
            MilestoneId, ProjectId, MilestoneStatus.InProgress, IsLocked: true, RowVersion: 2);

        var result = MilestoneLifecycleService.Transition(
            state, MilestoneStatus.UnderReview, expectedRowVersion: 2);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.MilestoneLocked, result.Error!.Code);
    }

    [Fact]
    public void Stale_Milestone_Revision_Is_Rejected()
    {
        var state = MilestoneExecutionState.CreateNew(MilestoneId, ProjectId);

        var result = MilestoneLifecycleService.Transition(
            state, MilestoneStatus.InProgress, expectedRowVersion: 9);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.StaleRevision, result.Error!.Code);
    }

    [Fact]
    public void EqualWeight_Progress_Averages_Unique_Tasks()
    {
        var result = MilestoneProgressCalculator.CalculateEqualWeight(
        [
            new TaskProgressInput(TaskA, 50),
            new TaskProgressInput(TaskB, 100)
        ]);

        Assert.True(result.IsSuccess);
        Assert.Equal(75, result.Value);
    }

    [Fact]
    public void DoubleCounted_Task_In_Progress_Inputs_Is_Rejected()
    {
        var result = MilestoneProgressCalculator.CalculateEqualWeight(
        [
            new TaskProgressInput(TaskA, 40),
            new TaskProgressInput(TaskA, 60)
        ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.DoubleCount, result.Error!.Code);
    }

    [Fact]
    public void Progress_Input_Out_Of_Range_Is_Rejected()
    {
        var result = MilestoneProgressCalculator.CalculateEqualWeight(
        [
            new TaskProgressInput(TaskA, -1)
        ]);

        Assert.False(result.IsSuccess);
        Assert.Equal(ExecutionErrorCode.ProgressOutOfRange, result.Error!.Code);
    }
}
