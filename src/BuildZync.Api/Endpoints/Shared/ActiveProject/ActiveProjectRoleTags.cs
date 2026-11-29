namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Swagger / OpenAPI tags so Active Project routes are grouped cleanly by stakeholder surface.
/// </summary>
public static class ActiveProjectRoleTags
{
    public const string Owner = "Owner - ActiveProject";
    public const string Contractor = "Contractor - ActiveProject";
    public const string Supervisor = "Supervisor - ActiveProject";
    public const string Admin = "Admin - ActiveProject";
    public const string Shared = "Shared - ActiveProject";

    public static string FromRoute(string routePath)
    {
        if (string.IsNullOrWhiteSpace(routePath))
            return Shared;

        if (routePath.StartsWith("/v1/owner/", StringComparison.OrdinalIgnoreCase))
            return Owner;
        if (routePath.StartsWith("/v1/contractor/", StringComparison.OrdinalIgnoreCase))
            return Contractor;
        if (routePath.StartsWith("/v1/supervisor/", StringComparison.OrdinalIgnoreCase))
            return Supervisor;
        if (routePath.StartsWith("/v1/admin/", StringComparison.OrdinalIgnoreCase))
            return Admin;

        return Shared;
    }
}
