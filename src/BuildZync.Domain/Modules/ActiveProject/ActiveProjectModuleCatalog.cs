namespace BuildZync.Domain.Modules.ActiveProject;

/// <summary>
/// Dev2-owned Active Project → Handover bounded contexts (M0-08 skeleton).
/// Folder names align with API v2.4 modules 05–11.
/// </summary>
public static class ActiveProjectModuleCatalog
{
    public const string OwnerDeveloper = "Dev2";

    public static IReadOnlyList<string> ModuleNames { get; } =
    [
        "PlanningQuality",
        "FieldOperations",
        "Procurement",
        "Documents",
        "Finance",
        "DecisionsVariations",
        "HandoverReviews",
        "Communications"
    ];

    public static bool Contains(string moduleName) =>
        ModuleNames.Contains(moduleName, StringComparer.Ordinal);
}
