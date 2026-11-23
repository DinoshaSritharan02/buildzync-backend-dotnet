namespace BuildZync.Domain.Modules.Procurement;

public sealed class ProcurementResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public ProcurementError? Error { get; }

    private ProcurementResult(T value)
    {
        Value = value;
        Error = null;
    }

    private ProcurementResult(ProcurementError error)
    {
        Value = default;
        Error = error;
    }

    public static ProcurementResult<T> Ok(T value) => new(value);

    public static ProcurementResult<T> Fail(string code, string message) =>
        new(new ProcurementError(code, message));
}
