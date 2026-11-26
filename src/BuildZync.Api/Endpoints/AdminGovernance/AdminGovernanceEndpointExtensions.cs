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
                maturity = "HTTP_WIRED_SYNTHETIC",
                projection = "metadata-only-by-default",
                userOrgSlice = "M7-03",
                registrySlice = "M7-04",
                announcementSlice = "M7-05",
                settingsSlice = "M7-06",
                note = "Operational Admin HTTP uses synthetic MFA fixtures until Dev1 session/MFA + M7-11."
            }))
            .WithName("ListAdminGovernanceModules");

        return app;
    }
}
