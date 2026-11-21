namespace BuildZync.Domain.Modules.DecisionsVariations;

public sealed class DecisionsVariationsResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public DecisionsVariationsError? Error { get; }

    private DecisionsVariationsResult(T value)
    {
        Value = value;
        Error = null;
    }

    private DecisionsVariationsResult(DecisionsVariationsError error)
    {
        Value = default;
        Error = error;
    }

    public static DecisionsVariationsResult<T> Ok(T value) => new(value);

    public static DecisionsVariationsResult<T> Fail(string code, string message) =>
        new(new DecisionsVariationsError(code, message));
}
