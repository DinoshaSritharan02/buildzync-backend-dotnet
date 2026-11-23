namespace BuildZync.Domain.Modules.PlanningQuality.Quality;

public sealed class QualityResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public QualityError? Error { get; }

    private QualityResult(T value)
    {
        Value = value;
        Error = null;
    }

    private QualityResult(QualityError error)
    {
        Value = default;
        Error = error;
    }

    public static QualityResult<T> Ok(T value) => new(value);

    public static QualityResult<T> Fail(string code, string message) =>
        new(new QualityError(code, message));
}
