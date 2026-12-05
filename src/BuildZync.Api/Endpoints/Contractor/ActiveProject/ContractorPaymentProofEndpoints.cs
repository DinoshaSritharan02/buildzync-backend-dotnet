using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Contractor PM Active Project remittance receipt attestation, dispute, reconciliation, and allocation endpoints.
/// </summary>
public static class ContractorPaymentProofEndpoints
{
    public static IEndpointRouteBuilder MapContractorPaymentProofEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/remittance",
                ListRemittance)
            .WithName("ListClaimRemittance")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists remittance proofs for a claim (ObjectKeys stripped).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/verify-remittance",
                VerifyRemittance)
            .WithName("VerifyClaimRemittance")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM attests received funds against a PendingPm remittance proof.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/dispute-remittance",
                DisputeRemittance)
            .WithName("DisputeClaimRemittance")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM disputes a PendingPm remittance proof (notes required; proof ≠ receipt).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/dispute",
                DisputeRemittance)
            .WithName("DisputeClaim")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM flags remittance discrepancy (register synonym of dispute-remittance).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/reconcile",
                ReconcileClaim)
            .WithName("ReconcileClaimPayments")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM reconciles claim after verified receipts+allocations cover total (proof alone never reconciles).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/payment-allocations",
                ListPaymentAllocations)
            .WithName("ListClaimPaymentAllocations")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists verified remittance allocations against a claim.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/payment-events",
                ListContractorPaymentEvents)
            .WithName("ListContractorPaymentEvents")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM lists project remittance proofs, allocations, and payment events.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/payment-events/received",
                SubmitPaymentEventReceived)
            .WithName("SubmitPaymentEventReceived")
            .WithTags(ActiveProjectRoleTags.Contractor)
            .WithSummary("PM records bank-confirmed credit (register synonym; claimId required).");

        return app;
    }

    private static Task<IResult> VerifyRemittance(
        Guid projectId,
        Guid claimId,
        VerifyRemittanceRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken) =>
        ActiveProjectPaymentProofSharedHelpers.VerifyRemittanceAsync(
            projectId, claimId, request, httpContext, actorFactory, projection, services, cancellationToken);

    private static Task<IResult> SubmitPaymentEventReceived(
        Guid projectId,
        PaymentEventReceivedRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        if (request is null || request.ClaimId == Guid.Empty)
            return Task.FromResult(ActiveProjectHttpHelpers.BadRequest("claimId is required on payment-events/received."));

        return ActiveProjectPaymentProofSharedHelpers.VerifyRemittanceAsync(
            projectId,
            request.ClaimId,
            new VerifyRemittanceRequest(
                request.PaymentRecordId,
                request.ReceivedAmountMinorUnits,
                request.Notes),
            httpContext,
            actorFactory,
            projection,
            services,
            cancellationToken);
    }

    private static async Task<IResult> ListRemittance(
        Guid projectId,
        Guid claimId,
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

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may list claim remittance proofs.");

        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var items = await proofs.ListForClaimAsync(projectId, claimId, gate.Actor, cancellationToken);
        var payload = items.Select(projection.Project).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> DisputeRemittance(
        Guid projectId,
        Guid claimId,
        DisputeRemittanceRequest? request,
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

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may dispute remittance proofs.");

        if (request is null || request.PaymentRecordId == Guid.Empty)
            return ActiveProjectHttpHelpers.BadRequest("paymentRecordId and disputeNotes are required.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var claim = await claims.GetAsync(projectId, claimId, gate.Actor, cancellationToken);
        if (claim is null)
            return Results.NotFound();

        var proof = await proofs.GetAsync(projectId, request.PaymentRecordId, gate.Actor, cancellationToken);
        if (proof is null || proof.ClaimId != claimId)
            return Results.NotFound();

        var disputed = PaymentProofService.DisputeProof(
            gate.Actor,
            claim,
            proof,
            request.DisputeNotes,
            DateTimeOffset.UtcNow);

        if (!disputed.IsSuccess)
            return ActiveProjectPaymentProofSharedHelpers.FinFailure(disputed.Error!);

        var result = disputed.Value!;
        proofs.Save(result.Record, result.Event);
        claims.Save(result.Claim);
        return Results.Ok(projection.Project(result.Record));
    }

    private static async Task<IResult> ReconcileClaim(
        Guid projectId,
        Guid claimId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        OwnerClaimProjectionPolicy claimProjection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may reconcile claims.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var claim = await claims.GetAsync(projectId, claimId, gate.Actor, cancellationToken);
        if (claim is null)
            return Results.NotFound();

        var proofRows = await proofs.ListForClaimAsync(projectId, claimId, gate.Actor, cancellationToken);
        var allocations = await proofs.ListAllocationsForClaimAsync(claimId, cancellationToken);

        var reconciled = PaymentProofService.ReconcileClaim(
            gate.Actor,
            claim,
            proofRows,
            allocations,
            DateTimeOffset.UtcNow);

        if (!reconciled.IsSuccess)
            return ActiveProjectPaymentProofSharedHelpers.FinFailure(reconciled.Error!);

        var result = reconciled.Value!;
        proofs.SaveReconcile(result.Claim, result.Event, result.Records);
        claims.Save(result.Claim);
        return Results.Ok(claimProjection.ToSummary(result.Claim));
    }

    private static async Task<IResult> ListPaymentAllocations(
        Guid projectId,
        Guid claimId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ActiveProjectHttpHelpers.ResolveAssignedAsync(
            httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may list claim payment allocations.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var claim = await claims.GetAsync(projectId, claimId, gate.Actor, cancellationToken);
        if (claim is null)
            return Results.NotFound();

        var allocations = await proofs.ListAllocationsForClaimAsync(claimId, cancellationToken);
        var payload = allocations.Select(a => new PaymentAllocationDto(
            a.Id,
            a.PaymentEventId,
            a.ClaimId,
            a.AllocatedAmountMinorUnits,
            a.AllocatedByUserId,
            a.CreatedAt)).ToList();
        return Results.Ok(payload);
    }

    private static async Task<IResult> ListContractorPaymentEvents(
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

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may list project payment events.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

        var claimRows = await claims.ListAsync(projectId, gate.Actor, cancellationToken);
        var proofDtos = new List<PaymentProofSummaryDto>();
        var allocationDtos = new List<PaymentAllocationDto>();
        foreach (var claim in claimRows)
        {
            var rows = await proofs.ListForClaimAsync(projectId, claim.Id, gate.Actor, cancellationToken);
            proofDtos.AddRange(rows.Select(projection.Project));

            var allocations = await proofs.ListAllocationsForClaimAsync(claim.Id, cancellationToken);
            allocationDtos.AddRange(allocations.Select(a => new PaymentAllocationDto(
                a.Id,
                a.PaymentEventId,
                a.ClaimId,
                a.AllocatedAmountMinorUnits,
                a.AllocatedByUserId,
                a.CreatedAt)));
        }

        var events = await proofs.ListEventsForProjectAsync(projectId, cancellationToken);
        var eventDtos = events.Select(e => new ExternalPaymentEventDto(
            e.Id,
            e.ProjectId,
            e.ClaimId,
            e.PaymentRecordId,
            e.EventType.ToString(),
            e.AmountMinorUnits,
            e.OccurredAt)).ToList();

        return Results.Ok(new ProjectPaymentEventsDto(proofDtos, allocationDtos, eventDtos));
    }
}
