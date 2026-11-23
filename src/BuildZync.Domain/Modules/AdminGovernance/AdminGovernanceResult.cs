namespace BuildZync.Domain.Modules.AdminGovernance;

public sealed class AdminGovernanceResult<T>
{
    public bool IsSuccess => Error is null;

    public T? Value { get; }

    public AdminGovernanceError? Error { get; }

    private AdminGovernanceResult(T value)
    {
        Value = value;
        Error = null;
    }

    private AdminGovernanceResult(AdminGovernanceError error)
    {
        Value = default;
        Error = error;
    }

    public static AdminGovernanceResult<T> Ok(T value) => new(value);

    public static AdminGovernanceResult<T> Fail(string code, string message) =>
        new(new AdminGovernanceError(code, message));
}
