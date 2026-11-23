namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

/// <summary>
/// Milestone progress inputs from child tasks. Rejects out-of-range values and double-counted task ids.
/// </summary>
public static class MilestoneProgressCalculator
{
    public static ExecutionResult<int> CalculateEqualWeight(IReadOnlyList<TaskProgressInput> inputs)
    {
        if (inputs.Count == 0)
            return ExecutionResult<int>.Ok(0);

        var seen = new HashSet<Guid>();
        var sum = 0;

        foreach (var input in inputs)
        {
            if (!seen.Add(input.TaskId))
            {
                return ExecutionResult<int>.Fail(
                    ExecutionErrorCode.DoubleCount,
                    $"Task '{input.TaskId}' appears more than once in progress inputs.");
            }

            if (input.CompletionPct is < 0 or > 100)
            {
                return ExecutionResult<int>.Fail(
                    ExecutionErrorCode.ProgressOutOfRange,
                    $"Task '{input.TaskId}' completion_pct {input.CompletionPct} is outside 0–100.");
            }

            sum += input.CompletionPct;
        }

        return ExecutionResult<int>.Ok(sum / inputs.Count);
    }
}
