namespace BuildZync.Domain.Modules.Communications;

public sealed class CommunicationsResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public CommunicationsError? Error { get; }

    private CommunicationsResult(T value)
    {
        Value = value;
        Error = null;
    }

    private CommunicationsResult(CommunicationsError error)
    {
        Value = default;
        Error = error;
    }

    public static CommunicationsResult<T> Ok(T value) => new(value);

    public static CommunicationsResult<T> Fail(string code, string message) =>
        new(new CommunicationsError(code, message));
}
