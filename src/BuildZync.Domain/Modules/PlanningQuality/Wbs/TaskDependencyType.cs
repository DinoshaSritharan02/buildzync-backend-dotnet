namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

/// <summary>Project-approved dependency modes (DB v3.2 T61).</summary>
public enum TaskDependencyType
{
    FinishStart = 0,
    StartStart = 1
}
