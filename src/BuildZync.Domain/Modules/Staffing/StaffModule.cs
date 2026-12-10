namespace BuildZync.Domain.Modules.Staffing;

/// <summary>
/// Company staff invite / assignment and Supervisor project-scope rules (M4-03).
/// Consumes opaque user/org/project ids — does not own Auth or EF schema.
/// </summary>
public static class StaffModule
{
    public const string Name = "Staffing";
    public const string OwnerDeveloper = "Dev2";
}
