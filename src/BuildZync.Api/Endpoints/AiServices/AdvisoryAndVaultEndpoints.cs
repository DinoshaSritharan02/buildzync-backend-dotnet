using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Advisory;
using Microsoft.AspNetCore.Mvc;

namespace BuildZync.Api.Endpoints.AiServices;

/// <summary>
/// Owner Advisory and Company AI Vault HTTP endpoints wired to EF-backed services.
/// </summary>
public static class AdvisoryAndVaultEndpoints
{
    public static IEndpointRouteBuilder MapAdvisoryAndVaultEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/v1/owner/advisory/match", MatchContractors)
            .RequireAuthorization()
            .WithTags("AiServices-Owner")
            .WithName("MatchAdvisoryContractors");

        endpoints.MapPost("/v1/owner/advisory/scope-draft", DraftScope)
            .RequireAuthorization()
            .WithTags("AiServices-Owner")
            .WithName("DraftAdvisoryScope");

        endpoints.MapPost("/v1/owner/advisory/budget-review", ReviewBudget)
            .RequireAuthorization()
            .WithTags("AiServices-Owner")
            .WithName("ReviewAdvisoryBudget");

        endpoints.MapPost("/v1/contractor/vault/query", QueryVault)
            .RequireAuthorization()
            .WithTags("AiServices-Vault")
            .WithName("QueryCompanyVault");

        endpoints.MapPost("/v1/contractor/vault/ingest-plan", PlanVaultIngestion)
            .RequireAuthorization()
            .WithTags("AiServices-Vault")
            .WithName("PlanCompanyVaultIngestion");

        endpoints.MapPost("/v1/contractor/vault/boq-draft", DraftVaultBoq)
            .RequireAuthorization()
            .WithTags("AiServices-Vault")
            .WithName("DraftCompanyVaultBoq");

        return endpoints;
    }

    private static async Task<IResult> MatchContractors(
        HttpContext http,
        MatchInput input,
        [FromServices] OwnerAdvisoryService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.MatchAsync(actor.Actor, input, quota: null, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> DraftScope(
        HttpContext http,
        ScopeDraftInput input,
        [FromServices] OwnerAdvisoryService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.DraftScopeAsync(actor.Actor, input, quota: null, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> ReviewBudget(
        HttpContext http,
        BudgetSanityInput input,
        [FromServices] OwnerAdvisoryService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ReviewBudgetAsync(actor.Actor, input, quota: null, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> QueryVault(
        HttpContext http,
        VaultQueryInput input,
        [FromServices] CompanyVaultService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.QueryAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> PlanVaultIngestion(
        HttpContext http,
        VaultIngestInput input,
        [FromServices] CompanyVaultService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.PlanIngestionAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> DraftVaultBoq(
        HttpContext http,
        BoqDraftInput input,
        [FromServices] CompanyVaultService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.DraftBoqAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static IResult Problem(string? failure, string traceId, string? detail = null)
    {
        var mapped = M2ProblemMapper.FromFailure(failure, traceId, detail);
        return Results.Json(mapped, statusCode: mapped.Status, contentType: ApiProblem.MediaType);
    }
}
