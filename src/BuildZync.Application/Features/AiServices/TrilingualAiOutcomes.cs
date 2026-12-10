namespace BuildZync.Application.Features.AiServices;

public sealed record AiOperationResult<T>(
    bool Succeeded,
    T? Value,
    string? FailureCode,
    string? ErrorMessage)
{
    public static AiOperationResult<T> Success(T value) => new(true, value, null, null);

    public static AiOperationResult<T> Failure(string code, string message) => new(false, default, code, message);

    public static AiOperationResult<T> NotFound(string message) => new(false, default, "not-found", message);

    public static AiOperationResult<T> Forbidden(string message) => new(false, default, "forbidden", message);
}
