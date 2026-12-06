using System.Text.Json;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Tender.Proposed;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace BuildZync.Api.Endpoints.Tender;

/// <summary>
/// Handler methods for the seven approved operations. They are not mapped by Program.
/// </summary>
public static class ApprovedTenderHandlers
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static async Task<IResult> CreateProject(
        HttpContext http,
        OwnerProjectWriteRequest? request,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (!actor.Authenticated)
        {
            return Problem(TenderHandlerResult.Problem("unauthenticated", http.TraceIdentifier));
        }

        return ToResult(await operations.CreateProjectAsync(actor.Actor, request, http.TraceIdentifier, cancellationToken));
    }

    public static async Task<IResult> ReadProject(
        HttpContext http,
        string projectId,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (!actor.Authenticated)
        {
            return Problem(TenderHandlerResult.Problem("unauthenticated", http.TraceIdentifier));
        }

        return ToResult(await operations.ReadProjectAsync(actor.Actor, projectId, http.TraceIdentifier, cancellationToken));
    }

    public static async Task<IResult> EditProject(
        HttpContext http,
        string projectId,
        OwnerProjectWriteRequest? request,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (!actor.Authenticated)
        {
            return Problem(TenderHandlerResult.Problem("unauthenticated", http.TraceIdentifier));
        }

        var ifMatch = http.Request.Headers.IfMatch.Count == 1
            ? http.Request.Headers.IfMatch.ToString()
            : http.Request.Headers.IfMatch.Count == 0 ? null : "malformed";
        return ToResult(await operations.EditProjectAsync(
            actor.Actor,
            projectId,
            request,
            ifMatch,
            http.TraceIdentifier,
            cancellationToken));
    }

    public static async Task<IResult> SearchDirectory(
        HttpContext http,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var query = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in http.Request.Query)
        {
            if (pair.Value.Count != 1)
            {
                return Problem(TenderHandlerResult.Problem("invalid-metadata", http.TraceIdentifier));
            }

            query[pair.Key] = pair.Value.ToString();
        }

        var result = await operations.SearchDirectoryAsync(query, http.TraceIdentifier, cancellationToken);
        if (result.StatusCode == TenderHandlerResult.Ok && result.Body is ContractorDirectoryResponse directory)
        {
            var lightweightCards = directory.Items
                .Select(card => card with
                {
                    ThumbnailUrl = TenderCoreEndpoints.ExternalizeOversizedContractorImage(
                        http.Request, card.OrganisationId, "thumbnail", card.ThumbnailUrl),
                    CoverImageUrl = TenderCoreEndpoints.ExternalizeOversizedContractorImage(
                        http.Request, card.OrganisationId, "cover", card.CoverImageUrl)
                })
                .ToArray();
            result = TenderHandlerResult.Success(
                TenderHandlerResult.Ok,
                directory with { Items = lightweightCards },
                result.ETag);
        }

        return ToResult(result);
    }

    public static async Task<IResult> CompareBids(
        HttpContext http,
        string projectId,
        string tenderId,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (!actor.Authenticated)
        {
            return Problem(TenderHandlerResult.Problem("unauthenticated", http.TraceIdentifier));
        }

        return ToResult(await operations.CompareBidsAsync(
            actor.Actor,
            projectId,
            tenderId,
            http.TraceIdentifier,
            cancellationToken));
    }

    public static async Task<IResult> DeclineInvitation(
        HttpContext http,
        string tenderId,
        TenderDeclineRequest? request,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (!actor.Authenticated)
        {
            return Problem(TenderHandlerResult.Problem("unauthenticated", http.TraceIdentifier));
        }

        return ToResult(await operations.DeclineInvitationAsync(
            actor.Actor,
            tenderId,
            request,
            http.TraceIdentifier,
            cancellationToken));
    }

    public static async Task<IResult> AcceptInvitation(
        HttpContext http,
        string tenderId,
        [FromServices] ApprovedTenderOperations operations,
        CancellationToken cancellationToken)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, cancellationToken);
        if (!actor.Authenticated)
        {
            return Problem(TenderHandlerResult.Problem("unauthenticated", http.TraceIdentifier));
        }

        if (await AcceptBodyIsPresentAsync(http.Request, cancellationToken))
        {
            return Problem(TenderHandlerResult.Problem("invalid-metadata", http.TraceIdentifier));
        }

        return ToResult(await operations.AcceptInvitationAsync(
            actor.Actor,
            tenderId,
            null,
            http.TraceIdentifier,
            cancellationToken));
    }

    /// <summary>
    /// The approved accept call has no body. Any content type, declared length,
    /// transfer encoding with bytes, or readable payload is invalid metadata.
    /// TenderAcceptRequest is not bound from HTTP.
    /// </summary>
    private static async ValueTask<bool> AcceptBodyIsPresentAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(request.ContentType) || request.Headers.ContentType.Count > 0)
        {
            return true;
        }

        if (request.ContentLength is > 0)
        {
            return true;
        }

        if (request.Body.CanSeek && request.Body.Length > request.Body.Position)
        {
            return true;
        }

        var lengthUnknown = request.ContentLength is null;
        var framed = request.Headers.TransferEncoding.Count > 0;
        if (!lengthUnknown && !framed)
        {
            return false;
        }

        request.EnableBuffering();
        var buffer = new byte[1];
        var read = await request.Body.ReadAsync(buffer.AsMemory(0, 1), cancellationToken);
        if (request.Body.CanSeek)
        {
            request.Body.Position = 0;
        }

        return read > 0;
    }

    private static IResult ToResult(TenderHandlerResult result) =>
        new EtagJsonResult(
            result.StatusCode,
            result.Body,
            result.ETag,
            result.Body is ApiProblem ? ApiProblem.MediaType : "application/json");

    private static IResult Problem(TenderHandlerResult result) => ToResult(result);

    private sealed class EtagJsonResult(int statusCode, object body, string? etag, string contentType) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            if (!string.IsNullOrWhiteSpace(etag))
            {
                httpContext.Response.Headers.ETag = etag;
            }

            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = contentType;
            await JsonSerializer.SerializeAsync(httpContext.Response.Body, body, body.GetType(), Json, httpContext.RequestAborted);
        }
    }
}
