namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Swagger / OpenAPI tags so Active Project routes are easy to find by actor surface.
/// </summary>
public static class ActiveProjectRoleTags
{
    public const string Owner = "ActiveProject-Owner";
    public const string Contractor = "ActiveProject-Contractor";
    public const string Supervisor = "ActiveProject-Supervisor";
    public const string Admin = "ActiveProject-Admin";
    public const string Shared = "ActiveProject-Shared";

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
