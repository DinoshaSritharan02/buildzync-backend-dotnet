namespace BuildZync.Domain.Modules.Staffing;

public sealed class StaffingResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public StaffingError? Error { get; }

    private StaffingResult(T value)
    {
        Value = value;
        Error = null;
    }

    private StaffingResult(StaffingError error)
    {
        Value = default;
        Error = error;
    }

    public static StaffingResult<T> Ok(T value) => new(value);

    public static StaffingResult<T> Fail(string code, string message) =>
        new(new StaffingError(code, message));
}

public sealed class StaffingResult
{
    public bool IsSuccess => Error is null;

    public StaffingError? Error { get; }

    private StaffingResult() => Error = null;

    private StaffingResult(StaffingError error) => Error = error;

    public static StaffingResult Ok() => new();

    public static StaffingResult Fail(string code, string message) =>
        new(new StaffingError(code, message));
}
