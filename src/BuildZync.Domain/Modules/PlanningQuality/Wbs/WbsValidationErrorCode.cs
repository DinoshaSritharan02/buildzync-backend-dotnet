namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

public static class WbsValidationErrorCode
{
    public const string CrossProjectRelationship = "WBS_CROSS_PROJECT";
    public const string InvalidParentLink = "WBS_INVALID_PARENT";
    public const string ParentNotFound = "WBS_PARENT_NOT_FOUND";
    public const string WorkPackageMismatch = "WBS_WORK_PACKAGE_MISMATCH";
    public const string DuplicateOrder = "WBS_DUPLICATE_ORDER";
    public const string NegativeOrder = "WBS_NEGATIVE_ORDER";
    public const string SelfDependency = "WBS_SELF_DEPENDENCY";
    public const string DuplicateDependency = "WBS_DUPLICATE_DEPENDENCY";
    public const string TaskNotFound = "WBS_TASK_NOT_FOUND";
    public const string DependencyCycle = "WBS_DEPENDENCY_CYCLE";
}
