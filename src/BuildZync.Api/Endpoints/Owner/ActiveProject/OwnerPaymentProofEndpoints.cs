using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Project Owner remittance proof submission and payment event listing endpoints.
/// BuildZync never transfers money in-app (Owner bank-slip ≠ PM receipt attestation).
/// </summary>
public static class OwnerPaymentProofEndpoints
{
    public static IEndpointRouteBuilder MapOwnerPaymentProofEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/bank-remittance",
                SubmitBankRemittance)
            .WithName("SubmitBankRemittance")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner submits external remittance proof (proof ≠ PM receipt).");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/payment-events",
                ListOwnerPaymentEvents)
            .WithName("ListOwnerPaymentEvents")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner lists external payment proofs and Contractor verification status.");

        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/payment-events/sent",
                SubmitPaymentEventSent)
            .WithName("SubmitPaymentEventSent")
            .WithTags(ActiveProjectRoleTags.Owner)
            .WithSummary("Owner records external payment sent (register synonym; claimId required).");

        return app;
    }

    private static Task<IResult> SubmitBankRemittance(
        Guid projectId,
        Guid claimId,
        BankRemittanceRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        ActiveProjectPaymentProofSharedHelpers.SubmitBankRemittanceAsync(
            projectId, claimId, request, httpContext, actorFactory, projection, services, cancellationToken);

    private static Task<IResult> SubmitPaymentEventSent(
        Guid projectId,
        PaymentEventSentRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (request is null || request.ClaimId == Guid.Empty)
            return Task.FromResult(ActiveProjectHttpHelpers.BadRequest("claimId is required on payment-events/sent."));

        return ActiveProjectPaymentProofSharedHelpers.SubmitBankRemittanceAsync(
            projectId,
            request.ClaimId,
            new BankRemittanceRequest(
                request.PaymentRef,
                request.PaymentMethod,
                request.BankName,
                request.AmountPaidMinorUnits,
                request.PaymentDate,
                request.SlipObjectKey),
            httpContext,
            actorFactory,
            projection,
            services,
            cancellationToken);
    }

    private static async Task<IResult> ListOwnerPaymentEvents(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may list Owner payment events.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var claimRows = await claims.ListAsync(projectId, gate.Actor, cancellationToken);
        var payload = new List<PaymentProofSummaryDto>();
        foreach (var claim in claimRows.Where(c => c.Status is not ClaimStatus.Draft))
        {
            var rows = await proofs.ListForClaimAsync(projectId, claim.Id, gate.Actor, cancellationToken);
            payload.AddRange(rows.Select(projection.Project));
        }

        return Results.Ok(payload);
    }
}
