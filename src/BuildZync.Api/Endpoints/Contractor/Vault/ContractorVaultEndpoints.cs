using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.CompanyVault;
using BuildZync.Domain.Modules.Advisory;
using Microsoft.AspNetCore.Mvc;

namespace BuildZync.Api.Endpoints.AiServices;

/// <summary>
/// Contractor Company AI Vault HTTP endpoints wired to EF-backed services.
/// </summary>
public static class ContractorVaultEndpoints
{
    public static IEndpointRouteBuilder MapContractorVaultEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var vault = endpoints.MapGroup("/v1/contractor/vault")
            .RequireAuthorization()
            .WithTags("Contractor - Company & Vault");

        vault.MapPost("/query", QueryVault)
            .WithName("QueryCompanyVault");

        vault.MapPost("/ingest-plan", PlanVaultIngestion)
            .WithName("PlanCompanyVaultIngestion");

        vault.MapPost("/boq-draft", DraftVaultBoq)
            .WithName("DraftCompanyVaultBoq");

        return endpoints;
    }

    private static async Task<IResult> QueryVault(
        HttpContext http,
        VaultQueryInput input,
        [FromServices] CompanyVaultService service,
        CancellationToken ct)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return AiServicesProblemHelper.Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.QueryAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return AiServicesProblemHelper.Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> PlanVaultIngestion(
        HttpContext http,
        VaultIngestInput input,
        [FromServices] CompanyVaultService service,
        CancellationToken ct)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return AiServicesProblemHelper.Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.PlanIngestionAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return AiServicesProblemHelper.Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }

    private static async Task<IResult> DraftVaultBoq(
        HttpContext http,
        BoqDraftInput input,
        [FromServices] CompanyVaultService service,
        CancellationToken ct)
    {
        var actor = await TenderSessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return AiServicesProblemHelper.Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.DraftBoqAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return AiServicesProblemHelper.Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome);
    }
}
