namespace BuildZync.Domain.Modules.FieldOperations;

public sealed class LedgerResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public LedgerError? Error { get; }

    private LedgerResult(T value)
    {
        Value = value;
        Error = null;
    }

    private LedgerResult(LedgerError error)
    {
        Value = default;
        Error = error;
    }

    public static LedgerResult<T> Ok(T value) => new(value);

    public static LedgerResult<T> Fail(string code, string message) =>
        new(new LedgerError(code, message));
}
