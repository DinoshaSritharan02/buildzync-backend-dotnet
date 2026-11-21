using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Api.Endpoints.AdminGovernance;

/// <summary>
/// M0-09 Admin governance API route groups. Consume Dev1 MFA; no commercial authority.
/// </summary>
public static class AdminGovernanceEndpointExtensions
{
    public static IEndpointRouteBuilder MapAdminGovernanceSkeletonEndpoints(this IEndpointRouteBuilder app)
    {
        var admin = app.MapGroup("/v1/admin")
            .WithTags("AdminGovernance")
            .WithDescription($"{AdminGovernanceModule.Name} owned by {AdminGovernanceModule.OwnerDeveloper}");

        admin.MapGet("/modules", () => Results.Ok(new
            {
                owner = AdminGovernanceModule.OwnerDeveloper,
                module = AdminGovernanceModule.Name,
                maturity = "DESIGN_PROPOSED",
                projection = "metadata-only-by-default",
                userOrgSlice = "M7-03",
                registrySlice = "M7-04",
                announcementSlice = "M7-05",
                settingsSlice = "M7-06",
                note = "Domain user/org/registry/announcements/settings ready; HTTP handlers await Dev1 MFA + M7-11 integrate."
            }))
            .WithName("ListAdminGovernanceModules");

        MapNotImplemented(admin, "/dashboard", "GetAdminDashboardSkeleton");
        MapNotImplemented(admin, "/verification-queue", "GetAdminVerificationQueueSkeleton");
        MapNotImplemented(admin, "/users", "GetAdminUsersSkeleton");
        MapNotImplemented(admin, "/projects", "GetAdminProjectsSkeleton");
        MapNotImplemented(admin, "/announcements", "GetAdminAnnouncementsSkeleton");
        MapNotImplemented(admin, "/audit", "GetAdminAuditSkeleton");
        MapNotImplemented(admin, "/settings", "GetAdminSettingsSkeleton");

        return app;
    }

    private static void MapNotImplemented(RouteGroupBuilder group, string pattern, string name)
    {
        group.MapGet(pattern, () => Results.Json(
                new
                {
                    title = "Not Implemented",
                    status = 501,
                    detail = "Dev2 Admin governance skeleton. M7-03..06 domain ready; HTTP wiring pending MFA + M7-11."
                },
                statusCode: StatusCodes.Status501NotImplemented))
            .WithName(name);
    }
}
