namespace BuildZync.Domain.Modules.PlanningQuality.Execution;

public sealed class ExecutionResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public ExecutionError? Error { get; }

    private ExecutionResult(T value)
    {
        Value = value;
        Error = null;
    }

    private ExecutionResult(ExecutionError error)
    {
        Value = default;
        Error = error;
    }

    public static ExecutionResult<T> Ok(T value) => new(value);

    public static ExecutionResult<T> Fail(string code, string message) =>
        new(new ExecutionError(code, message));
}
