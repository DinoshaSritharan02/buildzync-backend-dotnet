namespace BuildZync.Api.Endpoints.Tender;

/// <summary>
/// M2 core routes stay out of the active pipeline until the freeze is signed.
/// </summary>
public static class M2CoreEndpoints
{
    public const bool RoutesPublished = false;

    public static IEndpointRouteBuilder MapM2CoreEndpoints(this IEndpointRouteBuilder endpoints)
    {
        throw new InvalidOperationException(
            endpoints is null
                ? "M2 core routes stay unpublished until the contract freeze is signed."
                : "M2 core routes stay unpublished until the contract freeze is signed.");
    }
}
