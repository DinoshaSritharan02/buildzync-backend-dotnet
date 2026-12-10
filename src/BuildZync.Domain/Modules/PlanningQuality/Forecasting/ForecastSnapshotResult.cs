namespace BuildZync.Domain.Modules.PlanningQuality.Forecasting;

public sealed class ForecastSnapshotResult
{
    public bool IsSuccess => Error is null;

    public ForecastSnapshotError? Error { get; }

    private ForecastSnapshotResult() => Error = null;

    private ForecastSnapshotResult(ForecastSnapshotError error) => Error = error;

    public static ForecastSnapshotResult Ok() => new();

    public static ForecastSnapshotResult Fail(string code, string message) =>
        new(new ForecastSnapshotError(code, message));
}

public sealed class ForecastSnapshotResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public ForecastSnapshotError? Error { get; }

    private ForecastSnapshotResult(T value)
    {
        Value = value;
        Error = null;
    }

    private ForecastSnapshotResult(ForecastSnapshotError error)
    {
        Value = default;
        Error = error;
    }

    public static ForecastSnapshotResult<T> Ok(T value) => new(value);

    public static ForecastSnapshotResult<T> Fail(string code, string message) =>
        new(new ForecastSnapshotError(code, message));
}
