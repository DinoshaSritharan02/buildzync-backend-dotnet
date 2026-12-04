using System.Security.Claims;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Production session-backed actor gate for Active Project HTTP endpoints.
/// Resolves authenticated JWT principals via <see cref="IProductionActorResolver"/>,
/// falling back to synthetic fixture headers only when explicitly enabled in non-Production.
/// </summary>
internal static class SyntheticActorEndpointGate
{
    public const string SyntheticUserIdHeader = ActiveProjectReadEndpoints.SyntheticUserIdHeader;

    public static async Task<(ActorContext? Actor, IResult? Error)> ResolveActorAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        CancellationToken cancellationToken = default)
    {
        if (httpContext.User.Identity?.IsAuthenticated == true)
        {
            var userIdClaim = httpContext.User.FindFirstValue("sub")
                ?? httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
            var sessionFamilyId = httpContext.User.FindFirstValue("sid");
            var mfaVerified = string.Equals(
                httpContext.User.FindFirstValue("amr"),
                "mfa",
                StringComparison.Ordinal);

            var productionResolver = httpContext.RequestServices.GetService<IProductionActorResolver>();
            if (productionResolver is not null
                && !string.IsNullOrWhiteSpace(userIdClaim)
                && !string.IsNullOrWhiteSpace(sessionFamilyId))
            {
                var actor = await productionResolver.ResolveFromSessionAsync(
                    userIdClaim,
                    sessionFamilyId,
                    mfaVerified,
                    cancellationToken);

                if (actor is not null)
                {
                    return (actor, null);
                }
            }

            return (null, Results.Json(
                new
                {
                    title = "Unauthorized",
                    status = StatusCodes.Status401Unauthorized,
                    detail = "Authenticated session is no longer active or user membership could not be resolved."
                },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        if (!actorFactory.IsEnabled)
        {
            return (null, Results.Json(
                new
                {
                    title = "Unauthorized",
                    status = StatusCodes.Status401Unauthorized,
                    detail = "Authentication required. Provide a valid BuildZync Bearer access token."
                },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        if (!httpContext.Request.Headers.TryGetValue(SyntheticUserIdHeader, out var raw) ||
            !Guid.TryParse(raw.ToString(), out var userId) ||
            !actorFactory.TryCreate(userId, out var syntheticActor) ||
            syntheticActor is null)
        {
            return (null, Results.Json(
                new
                {
                    title = "Unauthorized",
                    status = StatusCodes.Status401Unauthorized,
                    detail = $"Provide a valid Bearer token or a trusted {SyntheticUserIdHeader} fixture header."
                },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        return (syntheticActor, null);
    }

    public static async Task<(ActorContext? Actor, IActiveProjectReadClient? Client, IResult? Error)> ResolveActorAndProjectClientAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        var actorGate = await ResolveActorAsync(httpContext, actorFactory, cancellationToken);
        if (actorGate.Error is not null)
            return (null, null, actorGate.Error);

        var client = services.GetService<IActiveProjectReadClient>();
        if (client is null)
        {
            return (null, null, Results.Json(
                new
                {
                    title = "Active Project read client unavailable",
                    status = StatusCodes.Status503ServiceUnavailable,
                    detail = "Register a production Active Project read adapter or enable synthetic fixtures."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        return (actorGate.Actor, client, null);
    }
}
