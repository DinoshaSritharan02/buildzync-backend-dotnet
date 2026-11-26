namespace BuildZync.Api.Endpoints.Tender;

/// <summary>
/// Route table for the approved handlers. The host does not call this type.
/// </summary>
public static class M2ApprovedEndpointMap
{
    public static readonly bool MountedOnHost = false;

    public static IEndpointRouteBuilder MapApprovedM2Handlers(this IEndpointRouteBuilder endpoints)
    {
        EnsureUnmounted();
        return Register(endpoints);
    }

    public static IEndpointRouteBuilder Register(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        EnsureUnmounted();
        endpoints.MapPost("/v1/owner/projects", M2ApprovedHandlers.CreateProject).RequireAuthorization();
        endpoints.MapGet("/v1/owner/projects/{projectId}", M2ApprovedHandlers.ReadProject).RequireAuthorization();
        endpoints.MapPatch("/v1/owner/projects/{projectId}", M2ApprovedHandlers.EditProject).RequireAuthorization();
        endpoints.MapGet("/v1/public/contractors", M2ApprovedHandlers.SearchDirectory);
        endpoints.MapGet(
            "/v1/owner/projects/{projectId}/tenders/{tenderId}/bids-comparison",
            M2ApprovedHandlers.CompareBids).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/tenders/{tenderId}/decline", M2ApprovedHandlers.DeclineInvitation)
            .RequireAuthorization();
        endpoints.MapPost("/v1/contractor/tenders/{tenderId}/accept", M2ApprovedHandlers.AcceptInvitation)
            .RequireAuthorization();
        return endpoints;
    }

    private static void EnsureUnmounted()
    {
        if (!MountedOnHost || M2CoreEndpoints.RoutesPublished)
        {
            throw new InvalidOperationException(
                "Approved M2 handlers stay unmounted until the M1 session bearer is registered and verified.");
        }
    }
}
