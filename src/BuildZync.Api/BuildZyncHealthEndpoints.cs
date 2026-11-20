using BuildZync.Infrastructure.Persistence;

namespace BuildZync.Api;

public static class BuildZyncHealthEndpoints
{
    public static WebApplication MapBuildZyncHealth(this WebApplication app)
    {
        app.MapGet("/health", () => Results.Ok(new HealthStatus("healthy")))
            .WithName("GetHealth");

        if (app.Environment.IsDevelopment())
        {
            app.MapGet("/health/db", async (BuildZyncDbContext db, CancellationToken cancellationToken) =>
            {
                try
                {
                    var canConnect = await db.Database.CanConnectAsync(cancellationToken);
                    return DatabaseHealthResult(canConnect);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    return DatabaseHealthResult(false);
                }
            })
            .WithName("GetDevelopmentDatabaseHealth");
        }

        return app;
    }

    public static IResult DatabaseHealthResult(bool canConnect) =>
        canConnect
            ? Results.Ok(new HealthStatus("healthy"))
            : Results.Json(new HealthStatus("unavailable"), statusCode: StatusCodes.Status503ServiceUnavailable);
}

public sealed record HealthStatus(string Status);
