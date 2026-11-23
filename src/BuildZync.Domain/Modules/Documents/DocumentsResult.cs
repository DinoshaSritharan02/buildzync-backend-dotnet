namespace BuildZync.Domain.Modules.Documents;

public sealed class DocumentsResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public DocumentsError? Error { get; }

    private DocumentsResult(T value)
    {
        Value = value;
        Error = null;
    }

    private DocumentsResult(DocumentsError error)
    {
        Value = default;
        Error = error;
    }

    public static DocumentsResult<T> Ok(T value) => new(value);

    public static DocumentsResult<T> Fail(string code, string message) =>
        new(new DocumentsError(code, message));
}
