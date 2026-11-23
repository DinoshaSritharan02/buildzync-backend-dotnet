namespace BuildZync.Domain.Modules.Finance;

public sealed class FinanceResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public FinanceError? Error { get; }

    private FinanceResult(T value)
    {
        Value = value;
        Error = null;
    }

    private FinanceResult(FinanceError error)
    {
        Value = default;
        Error = error;
    }

    public static FinanceResult<T> Ok(T value) => new(value);

    public static FinanceResult<T> Fail(string code, string message) =>
        new(new FinanceError(code, message));
}
