using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Batch-9 remittance proof HTTP: Owner bank-slip ≠ PM receipt attestation.
/// BuildZync never transfers money in-app.
/// </summary>
public static class ActiveProjectPaymentProofEndpoints
{
    public static IEndpointRouteBuilder MapActiveProjectPaymentProofEndpoints(
        this IEndpointRouteBuilder app)
    {
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/claims/{claimId:guid}/bank-remittance",
                SubmitBankRemittance)
            .WithName("SubmitBankRemittance")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner submits external remittance proof (proof ≠ PM receipt).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/remittance",
                ListRemittance)
            .WithName("ListClaimRemittance")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM lists remittance proofs for a claim (ObjectKeys stripped).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/verify-remittance",
                VerifyRemittance)
            .WithName("VerifyClaimRemittance")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM attests received funds against a PendingPm remittance proof.");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/dispute-remittance",
                DisputeRemittance)
            .WithName("DisputeClaimRemittance")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM disputes a PendingPm remittance proof (notes required; proof ≠ receipt).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/dispute",
                DisputeRemittance)
            .WithName("DisputeClaim")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM flags remittance discrepancy (register synonym of dispute-remittance).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/reconcile",
                ReconcileClaim)
            .WithName("ReconcileClaimPayments")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM reconciles claim after verified receipts+allocations cover total (proof alone never reconciles).");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/claims/{claimId:guid}/payment-allocations",
                ListPaymentAllocations)
            .WithName("ListClaimPaymentAllocations")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM lists verified remittance allocations against a claim.");

        app.MapGet(
                "/v1/contractor/projects/{projectId:guid}/payment-events",
                ListContractorPaymentEvents)
            .WithName("ListContractorPaymentEvents")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM lists project remittance proofs, allocations, and payment events.");

        app.MapGet(
                "/v1/owner/projects/{projectId:guid}/payment-events",
                ListOwnerPaymentEvents)
            .WithName("ListOwnerPaymentEvents")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner lists external payment proofs and Contractor verification status.");

        // Register v2.3 synonym paths (claimId required in body — no project-level invent).
        app.MapPost(
                "/v1/owner/projects/{projectId:guid}/payment-events/sent",
                SubmitPaymentEventSent)
            .WithName("SubmitPaymentEventSent")
            .WithTags("ActiveProject-Owner")
            .WithSummary("Owner records external payment sent (register synonym; claimId required).");

        app.MapPost(
                "/v1/contractor/projects/{projectId:guid}/payment-events/received",
                SubmitPaymentEventReceived)
            .WithName("SubmitPaymentEventReceived")
            .WithTags("ActiveProject-Contractor")
            .WithSummary("PM records bank-confirmed credit (register synonym; claimId required).");

        return app;
    }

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
            return Task.FromResult(BadRequest("claimId is required on payment-events/sent."));

        return SubmitBankRemittance(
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
            return Task.FromResult(BadRequest("claimId is required on payment-events/received."));

        return VerifyRemittance(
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

    private static async Task<IResult> SubmitBankRemittance(
        Guid projectId,
        Guid claimId,
        BankRemittanceRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may submit bank remittance proofs.");

        if (request is null)
            return BadRequest("Request body is required.");

        if (!Enum.TryParse<PaymentMethod>(request.PaymentMethod, ignoreCase: true, out var method))
            return BadRequest($"Unknown payment method '{request.PaymentMethod}'.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

        var claim = await claims.GetAsync(projectId, claimId, gate.Actor, cancellationToken);
        if (claim is null)
            return Results.NotFound();

        var existing = await proofs.ListForClaimAsync(projectId, claimId, gate.Actor, cancellationToken);
        var submitted = PaymentProofService.SubmitOwnerProof(
            gate.Actor,
            claim,
            request.PaymentRef,
            method,
            request.BankName,
            request.AmountPaidMinorUnits,
            request.PaymentDate,
            request.SlipObjectKey,
            existing,
            DateTimeOffset.UtcNow);

        if (!submitted.IsSuccess)
            return FinFailure(submitted.Error!);

        var result = submitted.Value!;
        // Guard: proof alone is never receipt.
        var notReceipt = PaymentProofService.RejectTreatingProofAsReceipt(result.Record);
        if (!notReceipt.IsSuccess && result.Record.PmVerificationStatus == PmVerificationStatus.PendingPm)
        {
            // Expected — PendingPm proofs must remain non-receipt. Continue save.
        }

        proofs.Save(result.Record, result.Event);
        claims.Save(result.Claim);
        return Results.Ok(projection.Project(result.Record));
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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list claim remittance proofs.");

        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (proofs is null)
            return Unavailable();

        var items = await proofs.ListForClaimAsync(projectId, claimId, gate.Actor, cancellationToken);
        var payload = items.Select(projection.Project).ToList();
        // Strip privacy: projection already omits ObjectKey / FileAsset.
        return Results.Ok(payload);
    }

    private static async Task<IResult> VerifyRemittance(
        Guid projectId,
        Guid claimId,
        VerifyRemittanceRequest? request,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may attest remittance receipt.");

        if (request is null)
            return BadRequest("paymentRecordId and receivedAmountMinorUnits are required.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

        var claim = await claims.GetAsync(projectId, claimId, gate.Actor, cancellationToken);
        if (claim is null)
            return Results.NotFound();

        var proof = await proofs.GetAsync(projectId, request.PaymentRecordId, gate.Actor, cancellationToken);
        if (proof is null || proof.ClaimId != claimId)
            return Results.NotFound();

        var others = await proofs.ListForClaimAsync(projectId, claimId, gate.Actor, cancellationToken);
        var attested = PaymentProofService.AttestPmReceived(
            gate.Actor,
            claim,
            proof,
            request.ReceivedAmountMinorUnits,
            others,
            DateTimeOffset.UtcNow,
            request.Notes);

        if (!attested.IsSuccess)
            return FinFailure(attested.Error!);

        var result = attested.Value!;
        proofs.Save(result.Record, result.Event, result.Allocation);
        claims.Save(result.Claim);
        return Results.Ok(projection.Project(result.Record));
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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may dispute remittance proofs.");

        if (request is null || request.PaymentRecordId == Guid.Empty)
            return BadRequest("paymentRecordId and disputeNotes are required.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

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
            return FinFailure(disputed.Error!);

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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may reconcile claims.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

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
            return FinFailure(reconciled.Error!);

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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list claim payment allocations.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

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
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ContractorPm)
            return Forbidden("Only the Contractor PM may list project payment events.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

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

    private static async Task<IResult> ListOwnerPaymentEvents(
        Guid projectId,
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        PaymentProofProjectionPolicy projection,
        IServiceProvider services,
        CancellationToken cancellationToken)
    {
        var gate = await ResolveAssigned(httpContext, actorFactory, services, projectId, cancellationToken);
        if (gate.Error is not null)
            return gate.Error;

        if (gate.Actor!.Role != ActorRole.ProjectOwner)
            return Forbidden("Only the Project Owner may list Owner payment events.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return Unavailable();

        var claimRows = await claims.ListAsync(projectId, gate.Actor, cancellationToken);
        var payload = new List<PaymentProofSummaryDto>();
        foreach (var claim in claimRows.Where(c => c.Status is not ClaimStatus.Draft))
        {
            var rows = await proofs.ListForClaimAsync(projectId, claim.Id, gate.Actor, cancellationToken);
            payload.AddRange(rows.Select(projection.Project));
        }

        return Results.Ok(payload);
    }

    private static async Task<(ActorContext? Actor, IResult? Error)> ResolveAssigned(
        HttpContext httpContext,
        ISyntheticActorContextFactory actorFactory,
        IServiceProvider services,
        Guid projectId,
        CancellationToken cancellationToken)
    {
        var gate = await SyntheticActorEndpointGate.ResolveActorAndProjectClientAsync(
            httpContext, actorFactory, services);
        if (gate.Error is not null)
            return (null, gate.Error);

        var snapshot = await gate.Client!.GetSnapshotAsync(projectId, gate.Actor!, cancellationToken);
        if (snapshot is null)
            return (null, Results.NotFound());

        return (gate.Actor, null);
    }

    private static IResult FinFailure(FinanceError error)
    {
        var status = error.Code switch
        {
            FinanceErrorCode.ActorNotInScope => StatusCodes.Status403Forbidden,
            FinanceErrorCode.MoneyTransferDenied => StatusCodes.Status403Forbidden,
            FinanceErrorCode.ProofNotReceipt => StatusCodes.Status409Conflict,
            FinanceErrorCode.InvalidState => StatusCodes.Status409Conflict,
            FinanceErrorCode.DuplicatePaymentRef => StatusCodes.Status409Conflict,
            FinanceErrorCode.OverClaimAllocation => StatusCodes.Status409Conflict,
            FinanceErrorCode.TotalsMismatch => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        return Results.Json(
            new
            {
                title = "Payment proof mutation rejected",
                status,
                code = error.Code,
                detail = error.Message
            },
            statusCode: status);
    }

    private static IResult Forbidden(string detail) =>
        Results.Json(
            new { title = "Forbidden", status = StatusCodes.Status403Forbidden, detail },
            statusCode: StatusCodes.Status403Forbidden);

    private static IResult BadRequest(string detail) =>
        Results.Json(
            new { title = "Bad Request", status = StatusCodes.Status400BadRequest, detail },
            statusCode: StatusCodes.Status400BadRequest);

    private static IResult Unavailable() =>
        Results.Json(
            new
            {
                title = "Service Unavailable",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Enable BuildZync:EnableSyntheticFixtures in Development/Testing."
            },
            statusCode: StatusCodes.Status503ServiceUnavailable);
}
