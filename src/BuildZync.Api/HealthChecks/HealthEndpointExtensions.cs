namespace BuildZync.Api.HealthChecks;

public static class HealthEndpointExtensions
{
    public static IEndpointRouteBuilder MapBuildZyncHealthEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/health", () => Results.Ok(new
            {
                status = "Healthy",
                service = "buildzync-backend-dotnet",
                utc = DateTimeOffset.UtcNow
            }))
            .WithName("GetHealth")
            .WithTags("Health");

        return app;
    }
}
