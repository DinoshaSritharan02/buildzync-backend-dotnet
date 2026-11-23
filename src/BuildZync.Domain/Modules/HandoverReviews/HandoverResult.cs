namespace BuildZync.Domain.Modules.HandoverReviews;

public sealed class HandoverResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public HandoverError? Error { get; }

    private HandoverResult(T value)
    {
        Value = value;
        Error = null;
    }

    private HandoverResult(HandoverError error)
    {
        Value = default;
        Error = error;
    }

    public static HandoverResult<T> Ok(T value) => new(value);

    public static HandoverResult<T> Fail(string code, string message) =>
        new(new HandoverError(code, message));
}
