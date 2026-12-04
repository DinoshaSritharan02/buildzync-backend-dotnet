using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Domain.Modules.Advisory;
using Microsoft.AspNetCore.Mvc;

namespace BuildZync.Api.Endpoints.AiServices;

/// <summary>
/// Project Owner Advisory AI HTTP endpoints wired to EF-backed services.
/// </summary>
public static class OwnerAdvisoryEndpoints
{
    public static IEndpointRouteBuilder MapOwnerAdvisoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var advisory = endpoints.MapGroup("/v1/owner/advisory")
            .RequireAuthorization()
            .WithTags("Owner - Advisory");

        advisory.MapPost("/match", MatchContractors)
            .WithName("MatchAdvisoryContractors");

        advisory.MapPost("/scope-draft", DraftScope)
            .WithName("DraftAdvisoryScope");

        advisory.MapPost("/budget-review", ReviewBudget)
            .WithName("ReviewAdvisoryBudget");

        return endpoints;
    }

    private static async Task<IResult> MatchContractors(
        HttpContext http,
        MatchInput input,
        [FromServices] OwnerAdvisoryService service,
        CancellationToken ct)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return AiServicesProblemHelper.Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.MatchAsync(actor.Actor, input, quota: null, ct);
        if (!outcome.Succeeded) return AiServicesProblemHelper.Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> DraftScope(
        HttpContext http,
        ScopeDraftInput input,
        [FromServices] OwnerAdvisoryService service,
        CancellationToken ct)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return AiServicesProblemHelper.Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.DraftScopeAsync(actor.Actor, input, quota: null, ct);
        if (!outcome.Succeeded) return AiServicesProblemHelper.Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> ReviewBudget(
        HttpContext http,
        BudgetSanityInput input,
        [FromServices] OwnerAdvisoryService service,
        CancellationToken ct)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return AiServicesProblemHelper.Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ReviewBudgetAsync(actor.Actor, input, quota: null, ct);
        if (!outcome.Succeeded) return AiServicesProblemHelper.Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }
}
