using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.Quotations;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;
using Microsoft.AspNetCore.Mvc;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record IssueTenderInvitationsRequest(
    string? Kind,
    IReadOnlyList<string?>? ContractorOrgIds,
    DateOnly? SubmissionDeadline,
    string? ClientSuppliedProjectId = null,
    string? ClientSuppliedOwnerUserId = null);

public sealed record SubmitQuotationRequest(long ExpectedRowVersion, string? ClientOrganisationId = null);

public sealed record ReviseQuotationRequest(string? ClientOrganisationId = null);

/// <summary>
/// Private tender invitation and quotation HTTP endpoints wired to EF-backed application services.
/// </summary>
public static class M2TenderExtendedEndpoints
{
    public static IEndpointRouteBuilder MapM2TenderExtendedEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/v1/owner/projects/{projectId}/invitations", IssueInvitations)
            .RequireAuthorization()
            .WithTags("Tender-Owner")
            .WithName("IssueOwnerProjectInvitations");

        endpoints.MapGet("/v1/owner/projects/{projectId}/invitations", ListOwnerProjectInvitations)
            .RequireAuthorization()
            .WithTags("Tender-Owner")
            .WithName("ListOwnerProjectInvitations");

        endpoints.MapGet("/v1/contractor/tenders", ListContractorTenders)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("ListContractorTenders");

        endpoints.MapGet("/v1/contractor/tenders/{tenderId}", GetContractorTender)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("GetContractorTender");

        endpoints.MapPost("/v1/contractor/tenders/{invitationId}/quotations", CreateQuotation)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("CreateContractorQuotation");

        endpoints.MapPut("/v1/contractor/quotations/{quotationId}", ReplaceQuotationDraft)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("ReplaceContractorQuotationDraft");

        endpoints.MapPost("/v1/contractor/quotations/{quotationId}/submit", SubmitQuotation)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("SubmitContractorQuotation");

        endpoints.MapPost("/v1/contractor/quotations/{quotationId}/revise", ReviseQuotation)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("ReviseContractorQuotation");

        endpoints.MapGet("/v1/contractor/quotations/{quotationId}", GetQuotation)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("GetContractorQuotation");

        endpoints.MapGet("/v1/contractor/tenders/{invitationId}/quotations", ListInvitationQuotations)
            .RequireAuthorization()
            .WithTags("Tender-Contractor")
            .WithName("ListContractorInvitationQuotations");

        return endpoints;
    }

    private static async Task<IResult> IssueInvitations(
        HttpContext http,
        string projectId,
        IssueTenderInvitationsRequest request,
        [FromServices] PrivateInvitationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.IssueAsync(
            actor.Actor,
            new InvitationIssueInput(
                projectId,
                request.Kind,
                request.ContractorOrgIds,
                request.SubmissionDeadline,
                request.ClientSuppliedProjectId,
                request.ClientSuppliedOwnerUserId),
            ct);

        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Created($"/v1/owner/projects/{projectId}/invitations", new
        {
            round = outcome.Round,
            invitations = outcome.Invitations
        });
    }

    private static async Task<IResult> ListOwnerProjectInvitations(
        HttpContext http,
        string projectId,
        [FromServices] PrivateInvitationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ReadForOwnerAsync(actor.Actor, projectId, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome.Invitations);
    }

    private static async Task<IResult> ListContractorTenders(
        HttpContext http,
        [FromServices] PrivateInvitationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ListOwnAsync(actor.Actor, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome.Invitations);
    }

    private static async Task<IResult> GetContractorTender(
        HttpContext http,
        string tenderId,
        [FromServices] PrivateInvitationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ReadOwnAsync(actor.Actor, tenderId, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome.Invitations?.FirstOrDefault());
    }

    private static async Task<IResult> CreateQuotation(
        HttpContext http,
        string invitationId,
        QuotationDraftInput request,
        [FromServices] QuotationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var input = request with { InvitationId = invitationId };
        var outcome = await service.CreateAsync(actor.Actor, input, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Created($"/v1/contractor/quotations/{outcome.Quotation!.Id}", new
        {
            quotation = outcome.Quotation,
            lines = outcome.Lines
        });
    }

    private static async Task<IResult> ReplaceQuotationDraft(
        HttpContext http,
        string quotationId,
        [FromHeader(Name = "If-Match")] string? ifMatch,
        QuotationDraftInput request,
        [FromServices] QuotationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var rowVersion = ParseRowVersion(ifMatch);
        var outcome = await service.ReplaceDraftAsync(actor.Actor, quotationId, request, rowVersion, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(new { quotation = outcome.Quotation, lines = outcome.Lines });
    }

    private static async Task<IResult> SubmitQuotation(
        HttpContext http,
        string quotationId,
        SubmitQuotationRequest request,
        [FromServices] QuotationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.SubmitAsync(actor.Actor, quotationId, request.ExpectedRowVersion, request.ClientOrganisationId, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome.Quotation);
    }

    private static async Task<IResult> ReviseQuotation(
        HttpContext http,
        string quotationId,
        ReviseQuotationRequest? request,
        [FromServices] QuotationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ReviseAsync(actor.Actor, quotationId, request?.ClientOrganisationId, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Created($"/v1/contractor/quotations/{outcome.Quotation!.Id}", new
        {
            quotation = outcome.Quotation,
            lines = outcome.Lines
        });
    }

    private static async Task<IResult> GetQuotation(
        HttpContext http,
        string quotationId,
        [FromServices] QuotationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ReadAsync(actor.Actor, quotationId, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(new { quotation = outcome.Quotation, lines = outcome.Lines });
    }

    private static async Task<IResult> ListInvitationQuotations(
        HttpContext http,
        string invitationId,
        [FromServices] QuotationApplicationService service,
        CancellationToken ct)
    {
        var actor = await M2SessionActor.ResolveAsync(http, ct);
        if (!actor.Authenticated) return Problem("unauthenticated", http.TraceIdentifier);

        var outcome = await service.ListOwnAsync(actor.Actor, invitationId, ct);
        if (!outcome.Succeeded) return Problem(outcome.Failure, http.TraceIdentifier, outcome.Message);
        return Results.Ok(outcome.History);
    }

    private static long ParseRowVersion(string? ifMatch)
    {
        if (string.IsNullOrWhiteSpace(ifMatch)) return 1L;
        var clean = ifMatch.Trim().Trim('"');
        return long.TryParse(clean, out var rv) ? rv : 1L;
    }

    private static IResult Problem(string? failure, string traceId, string? detail = null)
    {
        var mapped = M2ProblemMapper.FromFailure(failure, traceId, detail);
        return Results.Json(mapped, statusCode: mapped.Status, contentType: ApiProblem.MediaType);
    }
}
