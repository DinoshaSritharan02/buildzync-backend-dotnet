using System.Text.Json;
using BuildZync.Application.Abstractions;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared actor-scope resolution and standardized HTTP problem helpers used across Active Project endpoints.
/// </summary>
internal static class ActiveProjectHttpHelpers
{
    private static readonly JsonSerializerOptions WebJson = new(JsonSerializerDefaults.Web);

    public static async Task<(ActorContext? Actor, ActiveProjectSnapshotDto? Snapshot, IResult? Error)> ResolveAssignedAsync(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services, cancellationToken);
        if (gate.Error is not null)
            return (null, null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        return snapshot is null
            ? (null, null, Results.NotFound())
            : (gate.Actor, snapshot, null);
    }

    public static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    public static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);

    public static IResult Unavailable() =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);

    public static IResult DomainError(string title, int status, string code, string detail) =>
        Results.Json(new { title, status, code, detail }, statusCode: status);

    public static async Task<(T? Value, IResult? Error)> ReadJsonAsync<T>(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.ContentLength is 0)
        {
            return (default, null);
        }

        using var reader = new StreamReader(
            request.Body,
            System.Text.Encoding.UTF8,
            detectEncodingFromByteOrderMarks: false,
            leaveOpen: true);
        var raw = await reader.ReadToEndAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return (default, null);
        }

        try
        {
            var value = JsonSerializer.Deserialize<T>(raw, WebJson);
            return (value, null);
        }
        catch (JsonException)
        {
            return (default, BadRequest("Invalid JSON request body."));
        }
    }
}
