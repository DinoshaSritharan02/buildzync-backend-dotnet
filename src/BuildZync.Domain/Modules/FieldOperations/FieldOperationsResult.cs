namespace BuildZync.Domain.Modules.FieldOperations;

public sealed class FieldOperationsResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public FieldOperationsError? Error { get; }

    private FieldOperationsResult(T value)
    {
        Value = value;
        Error = null;
    }

    private FieldOperationsResult(FieldOperationsError error)
    {
        Value = default;
        Error = error;
    }

    public static FieldOperationsResult<T> Ok(T value) => new(value);

    public static FieldOperationsResult<T> Fail(string code, string message) =>
        new(new FieldOperationsError(code, message));
}
