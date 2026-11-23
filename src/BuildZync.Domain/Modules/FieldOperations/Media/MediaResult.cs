namespace BuildZync.Domain.Modules.FieldOperations.Media;

public sealed class MediaResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public MediaError? Error { get; }

    private MediaResult(T value)
    {
        Value = value;
        Error = null;
    }

    private MediaResult(MediaError error)
    {
        Value = default;
        Error = error;
    }

    public static MediaResult<T> Ok(T value) => new(value);

    public static MediaResult<T> Fail(string code, string message) =>
        new(new MediaError(code, message));
}
