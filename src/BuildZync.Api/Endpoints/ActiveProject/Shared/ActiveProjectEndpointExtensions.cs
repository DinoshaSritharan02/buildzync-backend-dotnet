using BuildZync.Domain.Modules.ActiveProject;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// M0-08 Active Project API route groups. Handlers remain 501 until feature contracts freeze.
/// Live handlers are filed under role folders (<c>Owner</c>, <c>Contractor</c>, <c>Supervisor</c>,
/// <c>Admin</c>, <c>Shared</c>). OpenAPI tags use <c>ActiveProject-Owner|Contractor|Supervisor|Admin|Shared</c>
/// from the route prefix so Swagger groups by actor.
/// </summary>
public static class ActiveProjectEndpointExtensions
{
    public static IEndpointRouteBuilder MapActiveProjectSkeletonEndpoints(this IEndpointRouteBuilder app)
    {
        var active = app.MapGroup("/v1/active")
            .WithTags("ActiveProject-Shared")
            .WithDescription($"Dev2 Active Project modules: {string.Join(", ", ActiveProjectModuleCatalog.ModuleNames)}");

        active.MapGet("/modules", () => Results.Ok(new
            {
                owner = ActiveProjectModuleCatalog.OwnerDeveloper,
                modules = ActiveProjectModuleCatalog.ModuleNames,
                maturity = "DESIGN_PROPOSED",
                note = "Skeleton only. Feature DTOs must be frozen before live integration."
            }))
            .WithName("ListActiveProjectModules");

        MapNotImplemented(active, "/projects/{projectId:guid}/planning", "GetPlanningSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/field-operations", "GetFieldOperationsSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/procurement", "GetProcurementSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/documents", "GetDocumentsSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/finance", "GetFinanceSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/variations", "GetVariationsSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/handover", "GetHandoverSkeleton");
        MapNotImplemented(active, "/projects/{projectId:guid}/communications", "GetCommunicationsSkeleton");

        return app;
    }

    private static void MapNotImplemented(RouteGroupBuilder group, string pattern, string name)
    {
        group.MapGet(pattern, () => Results.Json(
                new
                {
                    title = "Not Implemented",
                    status = 501,
                    detail = "Dev2 Active Project skeleton endpoint. Contract typing and domain implementation pending."
                },
                statusCode: StatusCodes.Status501NotImplemented))
            .WithName(name);
    }
}
