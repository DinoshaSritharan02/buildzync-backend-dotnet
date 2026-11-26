using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared synthetic-fixture actor gate for Dev2 Active Project HTTP endpoints.
/// </summary>
internal static class SyntheticActorEndpointGate
{
    public const string SyntheticUserIdHeader = ActiveProjectReadEndpoints.SyntheticUserIdHeader;

    public static (ActorContext? Actor, IResult? Error) ResolveActor(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory)
    {
        if (!actorFactory.IsEnabled)
        {
            return (null, Results.Json(
                new
                {
                    title = "Unauthorized",
                    status = StatusCodes.Status401Unauthorized,
                    detail = "Production session authentication is not wired for this route yet. Synthetic fixture actors are disabled."
                },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        if (!httpContext.Request.Headers.TryGetValue(SyntheticUserIdHeader, out var raw) ||
            !Guid.TryParse(raw.ToString(), out var userId) ||
            !actorFactory.TryCreate(userId, out var actor) ||
            actor is null)
        {
            return (null, Results.Json(
                new
                {
                    title = "Unauthorized",
                    status = StatusCodes.Status401Unauthorized,
                    detail = $"Provide a trusted {SyntheticUserIdHeader} that exists in the synthetic fixture directory."
                },
                statusCode: StatusCodes.Status401Unauthorized));
        }

        return (actor, null);
    }

    public static (ActorContext? Actor, IActiveProjectReadClient? Client, IResult? Error) ResolveActorAndProjectClient(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services)
    {
        var actorGate = ResolveActor(httpContext, actorFactory);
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
                    detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing, or register a production Active Project read adapter."
                },
                statusCode: StatusCodes.Status503ServiceUnavailable));
        }

        return (actorGate.Actor, client, null);
    }
}
