namespace BuildZync.Api.Endpoints.Tender;

/// <summary>
/// Route table for the approved M2 Tender & Owner Project handlers.
/// </summary>
public static class M2ApprovedEndpointMap
{
    public static readonly bool MountedOnHost = true;

    public static IEndpointRouteBuilder MapApprovedM2Handlers(this IEndpointRouteBuilder endpoints)
    {
        EnsureUnmounted();
        return Register(endpoints);
    }

    public static IEndpointRouteBuilder Register(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        EnsureUnmounted();
        var routes = endpoints.MapGroup("").RequireCors("BuildZyncSessionBrowser");
        routes.MapPost("/v1/owner/projects", M2ApprovedHandlers.CreateProject)
            .WithTags("Owner - Tender & Agreements")
            .RequireAuthorization();
        routes.MapGet("/v1/owner/projects/{projectId}", M2ApprovedHandlers.ReadProject)
            .WithTags("Owner - Tender & Agreements")
            .RequireAuthorization();
        routes.MapPatch("/v1/owner/projects/{projectId}", M2ApprovedHandlers.EditProject)
            .WithTags("Owner - Tender & Agreements")
            .RequireAuthorization();
        routes.MapGet("/v1/public/contractors", M2ApprovedHandlers.SearchDirectory)
            .WithTags("Shared - Tender & Public");
        routes.MapGet(
            "/v1/owner/projects/{projectId}/tenders/{tenderId}/bids-comparison",
            M2ApprovedHandlers.CompareBids)
            .WithTags("Owner - Tender & Agreements")
            .RequireAuthorization();
        routes.MapPost("/v1/contractor/tenders/{tenderId}/decline", M2ApprovedHandlers.DeclineInvitation)
            .WithTags("Contractor - Tender & Agreements")
            .RequireAuthorization();
        routes.MapPost("/v1/contractor/tenders/{tenderId}/accept", M2ApprovedHandlers.AcceptInvitation)
            .WithTags("Contractor - Tender & Agreements")
            .RequireAuthorization();
        return endpoints;
    }

    private static void EnsureUnmounted()
    {
        if (!MountedOnHost)
        {
            throw new InvalidOperationException(
                "Approved M2 handlers stay unmounted until the M1 session bearer is registered and verified.");
        }
    }
}
