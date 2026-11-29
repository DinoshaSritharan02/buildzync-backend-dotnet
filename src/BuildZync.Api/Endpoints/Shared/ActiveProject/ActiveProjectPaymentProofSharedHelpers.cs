using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.Finance;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;

namespace BuildZync.Api.Endpoints.ActiveProject;

/// <summary>
/// Shared payment proof validation, persistence, and error helpers for Owner and Contractor payment proof endpoints.
/// </summary>
internal static class ActiveProjectPaymentProofSharedHelpers
{
    public static async Task<IResult> SubmitBankRemittanceAsync(
        Guid projectId,
        Guid claimId,
        BankRemittanceRequest? request,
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
            return ActiveProjectHttpHelpers.Forbidden("Only the Project Owner may submit bank remittance proofs.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("Request body is required.");

        if (!Enum.TryParse<PaymentMethod>(request.PaymentMethod, ignoreCase: true, out var method))
            return ActiveProjectHttpHelpers.BadRequest($"Unknown payment method '{request.PaymentMethod}'.");

        var claims = services.GetService<IClaimWorkspace>();
        var proofs = services.GetService<IPaymentProofWorkspace>();
        if (claims is null || proofs is null)
            return ActiveProjectHttpHelpers.Unavailable();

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
        _ = PaymentProofService.RejectTreatingProofAsReceipt(result.Record);

        proofs.Save(result.Record, result.Event);
        claims.Save(result.Claim);
        return Results.Ok(projection.Project(result.Record));
    }

    public static async Task<IResult> VerifyRemittanceAsync(
        Guid projectId,
        Guid claimId,
        VerifyRemittanceRequest? request,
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
            return ActiveProjectHttpHelpers.Forbidden("Only the Contractor PM may attest remittance receipt.");

        if (request is null)
            return ActiveProjectHttpHelpers.BadRequest("paymentRecordId and receivedAmountMinorUnits are required.");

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

    public static IResult FinFailure(FinanceError error)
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

        return ActiveProjectHttpHelpers.DomainError(
            "Payment proof mutation rejected",
            status,
            error.Code.ToString(),
            error.Message);
    }
}
