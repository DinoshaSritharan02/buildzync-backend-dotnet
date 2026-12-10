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
            .WithTags("Admin - Governance")
            .WithDescription($"{AdminGovernanceModule.Name} owned by {AdminGovernanceModule.OwnerDeveloper}");

        admin.MapGet("/modules", () => Results.Ok(new
            {
                owner = AdminGovernanceModule.OwnerDeveloper,
                module = AdminGovernanceModule.Name,
                maturity = "LIVE_DB_BACKED",
                projection = "metadata-only-by-default",
                userOrgSlice = "M7-03",
                registrySlice = "M7-04",
                announcementSlice = "M7-05",
                settingsSlice = "M7-06",
                note = "Operational Admin HTTP is backed by PostgreSQL EfAdminGovernanceWorkspace and M1 session/MFA."
            }))
            .WithName("ListAdminGovernanceModules");

        return app;
    }
}
