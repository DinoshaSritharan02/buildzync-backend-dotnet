using BuildZync.Application.Features.TenderApi;
using BuildZync.Contracts;

namespace BuildZync.Api.Endpoints.AiServices;

/// <summary>
/// Shared HTTP problem mapping for Owner Advisory and Contractor Company Vault AI endpoints.
/// </summary>
internal static class AiServicesProblemHelper
{
    public static IResult Problem(string? failure, string traceId, string? detail = null)
    {
        var mapped = TenderProblemMapper.FromFailure(failure, traceId, detail);
        return Results.Json(mapped, statusCode: mapped.Status, contentType: ApiProblem.MediaType);
    }
}
