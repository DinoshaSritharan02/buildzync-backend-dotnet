namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

public sealed class WbsValidationResult
{
    public bool IsValid => Errors.Count == 0;

    public IReadOnlyList<WbsValidationError> Errors { get; }

    private WbsValidationResult(IReadOnlyList<WbsValidationError> errors) =>
        Errors = errors;

    public static WbsValidationResult Success() =>
        new([]);

    public static WbsValidationResult Failure(params WbsValidationError[] errors) =>
        new(errors);

    public static WbsValidationResult Failure(IEnumerable<WbsValidationError> errors) =>
        new(errors.ToList());

    public WbsValidationResult Merge(WbsValidationResult other)
    {
        if (other.IsValid)
            return this;

        if (IsValid)
            return other;

        return Failure(Errors.Concat(other.Errors));
    }
}
