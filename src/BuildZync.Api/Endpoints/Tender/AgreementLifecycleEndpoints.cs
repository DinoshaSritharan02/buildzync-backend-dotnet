using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.AgreementLifecycle;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Tender;

public sealed record SelectQuotationRequest(
    int QuotationVersion,
    long? AgreedContractSumMinorUnits = null,
    long? ExpectedProjectRowVersion = null,
    string? ClientOrganisationId = null);

public sealed record ReviseAgreementRequest(
    long AgreedContractSumMinorUnits,
    long? ExpectedRowVersion = null);

public sealed record AgreementConfirmRequest(
    int ExpectedVersion,
    string? ExpectedFingerprint = null,
    long? ExpectedRowVersion = null,
    string? ClientOrganisationId = null);

public sealed record ReturnAgreementRequest(
    int ExpectedVersion,
    string Reason,
    long? ExpectedRowVersion = null);

public sealed record AnalyseBoqRiskRequest(string? UntrustedText = null);

public sealed record CompareQuotationsAiRequest(IReadOnlyList<string>? QuotationVersionIds = null);

public sealed record ExplainAgreementRequest(int ExpectedVersion);

public static class AgreementLifecycleEndpoints
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapAgreementLifecycleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost("/v1/owner/projects/{projectId}/tenders/{tenderId}/quotes/{quotationId}/select", SelectQuotation)
            .RequireAuthorization();
        endpoints.MapPost("/v1/owner/projects/{projectId}/tenders/{tenderId}/quotes/{quotationId}/award", SelectQuotation)
            .RequireAuthorization();

        endpoints.MapGet("/v1/agreements/{agreementId}", ReadAgreement).RequireAuthorization();
        endpoints.MapPost("/v1/owner/agreements/{agreementId}/revise", ReviseAgreement).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/agreements/{agreementId}/return", ReturnAgreement).RequireAuthorization();
        endpoints.MapPost("/v1/owner/agreements/{agreementId}/sign", ConfirmOwnerAgreement).RequireAuthorization();
        endpoints.MapPost("/v1/contractor/agreements/{agreementId}/sign", ConfirmContractorAgreement).RequireAuthorization();

        // M3-06 Advisory AI (04 Quotation Comparison, 05 BOQ Risk, 06 Agreement Explanation)
        endpoints.MapPost("/v1/owner/projects/{projectId}/ai/compare-quotations", CompareQuotationsAi).RequireAuthorization();
        endpoints.MapPost("/v1/owner/quotations/{quotationId}/ai/boq-risks", AnalyseBoqRisksAi).RequireAuthorization();
        endpoints.MapPost("/v1/agreements/{agreementId}/ai/explain", ExplainAgreementAi).RequireAuthorization();
        endpoints.MapPost("/v1/owner/agreements/{agreementId}/ai/explain", ExplainAgreementAi).RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> SelectQuotation(
        string projectId,
        string tenderId,
        string quotationId,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return Problem(401, "unauthenticated", "Authentication required.", http.TraceIdentifier);

        var req = await ReadJsonAsync<SelectQuotationRequest>(http.Request, cancellationToken);
        if (req is null || req.QuotationVersion < 1)
        {
            return Problem(400, "invalid-metadata", "QuotationVersion >= 1 is required.", http.TraceIdentifier);
        }

        var outcome = await service.SelectSubmittedQuotationAsync(
            resolved.Actor,
            projectId,
            tenderId,
            quotationId,
            req.QuotationVersion,
            req.AgreedContractSumMinorUnits,
            req.ExpectedProjectRowVersion,
            req.ClientOrganisationId,
            http.TraceIdentifier,
            cancellationToken);

        return MapOutcome(outcome, http.TraceIdentifier, createdStatus: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ReadAgreement(
        string agreementId,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var outcome = await service.ReadAgreementAsync(resolved.Actor, agreementId, cancellationToken);
        return MapOutcome(outcome, http.TraceIdentifier);
    }

    private static async Task<IResult> ReviseAgreement(
        string agreementId,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return Problem(401, "unauthenticated", "Authentication required.", http.TraceIdentifier);

        var req = await ReadJsonAsync<ReviseAgreementRequest>(http.Request, cancellationToken);
        if (req is null)
        {
            return Problem(400, "invalid-metadata", "Invalid agreement revision payload.", http.TraceIdentifier);
        }

        long? expectedRowVersion = req.ExpectedRowVersion;
        var ifMatch = http.Request.Headers.IfMatch.ToString();
        if (!string.IsNullOrWhiteSpace(ifMatch))
        {
            var pre = M2Preconditions.ParseIfMatch(ifMatch);
            if (!pre.Succeeded) return Problem(400, pre.Failure ?? "precondition-malformed", "Invalid If-Match ETag.", http.TraceIdentifier);
            expectedRowVersion = pre.RowVersion;
        }

        var outcome = await service.ReviseAgreementAsync(
            resolved.Actor, agreementId, req.AgreedContractSumMinorUnits, expectedRowVersion, http.TraceIdentifier, cancellationToken);
        return MapOutcome(outcome, http.TraceIdentifier);
    }

    private static async Task<IResult> ReturnAgreement(
        string agreementId,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return Problem(401, "unauthenticated", "Authentication required.", http.TraceIdentifier);

        var req = await ReadJsonAsync<ReturnAgreementRequest>(http.Request, cancellationToken);
        if (req is null)
        {
            return Problem(400, "invalid-metadata", "Invalid return request payload.", http.TraceIdentifier);
        }

        var outcome = await service.ReturnAgreementAsync(
            resolved.Actor, agreementId, req.ExpectedVersion, req.ExpectedRowVersion, req.Reason, http.TraceIdentifier, cancellationToken);
        return MapOutcome(outcome, http.TraceIdentifier);
    }

    private static Task<IResult> ConfirmOwnerAgreement(
        string agreementId,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken) =>
        ConfirmPartyAsync(agreementId, ActorRole.Owner, http, service, cancellationToken);

    private static Task<IResult> ConfirmContractorAgreement(
        string agreementId,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken) =>
        ConfirmPartyAsync(agreementId, ActorRole.ContractorPm, http, service, cancellationToken);

    private static async Task<IResult> ConfirmPartyAsync(
        string agreementId,
        ActorRole requiredRole,
        HttpContext http,
        EfAgreementLifecycleService service,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return Problem(401, "unauthenticated", "Authentication required.", http.TraceIdentifier);
        if (resolved.Actor.Role != requiredRole) return Problem(403, "wrong-role", "Forbidden for this role.", http.TraceIdentifier);

        var req = await ReadJsonAsync<AgreementConfirmRequest>(http.Request, cancellationToken);
        if (req is null || req.ExpectedVersion < 1)
        {
            return Problem(400, "invalid-metadata", "ExpectedVersion >= 1 is required.", http.TraceIdentifier);
        }

        long? expectedRowVersion = req.ExpectedRowVersion;
        var ifMatch = http.Request.Headers.IfMatch.ToString();
        if (!string.IsNullOrWhiteSpace(ifMatch))
        {
            var pre = M2Preconditions.ParseIfMatch(ifMatch);
            if (!pre.Succeeded) return Problem(400, pre.Failure ?? "precondition-malformed", "Invalid If-Match ETag.", http.TraceIdentifier);
            expectedRowVersion = pre.RowVersion;
        }

        var remoteIp = http.Connection.RemoteIpAddress?.ToString();
        var ipHash = string.IsNullOrWhiteSpace(remoteIp)
            ? null
            : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(remoteIp))).ToLowerInvariant();

        var outcome = await service.ConfirmAgreementAsync(
            resolved.Actor,
            agreementId,
            req.ExpectedVersion,
            req.ExpectedFingerprint,
            expectedRowVersion,
            req.ClientOrganisationId,
            ipHash,
            http.TraceIdentifier,
            cancellationToken);

        return MapOutcome(outcome, http.TraceIdentifier);
    }

    private static async Task<IResult> CompareQuotationsAi(
        string projectId,
        HttpContext http,
        BuildZyncDbContext db,
        IAdvisoryModelProvider? provider,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return Problem(401, "unauthenticated", "Authentication required.", http.TraceIdentifier);
        if (resolved.Actor.Role != ActorRole.Owner) return Problem(403, "wrong-role", "Only project owner can compare quotations.", http.TraceIdentifier);

        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (project is null || !string.Equals(project.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal))
        {
            return Problem(404, "not-found", "Project not found.", http.TraceIdentifier);
        }

        var req = await ReadJsonAsync<CompareQuotationsAiRequest>(http.Request, cancellationToken);
        var allSubmitted = await db.Set<Quotation>().AsNoTracking()
            .Where(q => q.ProjectId == projectId && q.Status == Domain.Modules.Tender.Quotations.QuotationStatuses.Submitted)
            .ToListAsync(cancellationToken);
        var quotes = allSubmitted
            .GroupBy(q => q.TenderInvitationId)
            .Select(g => g.OrderByDescending(q => q.VersionNo).ThenByDescending(q => q.SubmittedAt).First())
            .ToList();
        if (req?.QuotationVersionIds is { Count: > 0 })
        {
            var requestedIds = req.QuotationVersionIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToHashSet(StringComparer.Ordinal);
            quotes = quotes.Where(q => requestedIds.Contains(q.Id)).ToList();
            if (quotes.Count != requestedIds.Count)
            {
                return Problem(404, "not-found", "One or more requested quotation versions are not latest submitted versions for this project.", http.TraceIdentifier);
            }
        }

        var quotes = await db.Set<Quotation>().AsNoTracking()
            .Where(q => q.ProjectId == projectId && q.Status == Domain.Modules.Tender.Quotations.QuotationStatuses.Submitted)
            .ToListAsync(cancellationToken);
        var qIds = quotes.Select(q => q.Id).ToArray();
        var lines = qIds.Length == 0
            ? new List<QuotationLineItem>()
            : await db.Set<QuotationLineItem>().AsNoTracking().Where(l => qIds.Contains(l.QuotationId)).ToListAsync(cancellationToken);
        var byQuote = lines.GroupBy(l => l.QuotationId).ToDictionary(g => g.Key, g => (IReadOnlyList<QuotationLineItem>)g.ToArray());

        var advisory = M3AdvisoryRules.Compare(projectId, quotes, byQuote);
        if (!advisory.Succeeded || advisory.Value is null)
        {
            return Problem(400, advisory.Failure ?? "unavailable", advisory.Message, http.TraceIdentifier);
        }

        var (providerState, providerError) = await ProbeProviderAsync(provider, M3AdvisoryFeatures.QuotationComparison, http.TraceIdentifier, cancellationToken);
        if (providerError is not null) return providerError;

        return Results.Ok(advisory.Value with { ProviderState = providerState });
        return advisory.Succeeded
            ? Results.Ok(advisory.Value)
            : Problem(400, advisory.Failure ?? "unavailable", advisory.Message, http.TraceIdentifier);
    }

    private static async Task<IResult> AnalyseBoqRisksAi(
        string quotationId,
        HttpContext http,
        BuildZyncDbContext db,
        IAdvisoryModelProvider? provider,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        if (resolved.Actor is null) return Problem(401, "unauthenticated", "Authentication required.", http.TraceIdentifier);

        var quote = await db.Set<Quotation>().AsNoTracking().FirstOrDefaultAsync(q => q.Id == quotationId, cancellationToken);
        if (quote is null) return Problem(404, "not-found", "Quotation not found.", http.TraceIdentifier);

        var authorized = false;
        if (resolved.Actor.Role == ActorRole.Owner)
        {
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == quote.ProjectId, cancellationToken);
            authorized = project is not null
                && string.Equals(project.OwnerUserId, resolved.Actor.UserId, StringComparison.Ordinal)
                && quote.Status == Domain.Modules.Tender.Quotations.QuotationStatuses.Submitted;
        }
        else if (resolved.Actor.Role == ActorRole.ContractorPm)
        {
            var memberships = await db.Set<OrganisationMembership>().AsNoTracking()
                .Where(m => m.UserId == resolved.Actor.UserId)
                .ToListAsync(cancellationToken);
            authorized = PrivateInvitationRules.ActivePmOrgIds(resolved.Actor.UserId, memberships).Contains(quote.OrgId, StringComparer.Ordinal);
        }

        if (!authorized) return Problem(404, "not-found", "Quotation not found.", http.TraceIdentifier);

        var req = await ReadJsonAsync<AnalyseBoqRiskRequest>(http.Request, cancellationToken);
        var lines = await db.Set<QuotationLineItem>().AsNoTracking()
            .Where(l => l.QuotationId == quotationId)
            .ToListAsync(cancellationToken);
        var advisory = M3AdvisoryRules.AnalyseBoq(quote, lines, req?.UntrustedText);
        if (!advisory.Succeeded || advisory.Value is null)
        {
            return Problem(400, advisory.Failure ?? "unavailable", advisory.Message, http.TraceIdentifier);
        }

        var (providerState, providerError) = await ProbeProviderAsync(provider, M3AdvisoryFeatures.BoqRisk, http.TraceIdentifier, cancellationToken);
        if (providerError is not null) return providerError;

        return Results.Ok(advisory.Value with { ProviderState = providerState });
        return advisory.Succeeded
            ? Results.Ok(advisory.Value)
            : Problem(400, advisory.Failure ?? "unavailable", advisory.Message, http.TraceIdentifier);
    }

    private static async Task<IResult> ExplainAgreementAi(
        string agreementId,
        HttpContext http,
        EfAgreementLifecycleService service,
        IAdvisoryModelProvider? provider,
        CancellationToken cancellationToken)
    {
        var resolved = await M2SessionActor.ResolveAsync(http, cancellationToken);
        var read = await service.ReadAgreementAsync(resolved.Actor, agreementId, cancellationToken);
        if (!read.Succeeded || read.Snapshot is null || read.Agreement is null)
        {
            return MapOutcome(read, http.TraceIdentifier);
        }

        var req = await ReadJsonAsync<ExplainAgreementRequest>(http.Request, cancellationToken);
        var expectedVersion = req?.ExpectedVersion ?? read.Snapshot.Version;
        var explained = M3AdvisoryRules.Explain(read.Snapshot, expectedVersion, read.Snapshot.ProjectId);
        if (!explained.Succeeded || explained.Value is null)
        {
            return Problem(412, explained.Failure ?? "stale-version", explained.Message, http.TraceIdentifier);
        }

        var (providerState, providerError) = await ProbeProviderAsync(provider, M3AdvisoryFeatures.AgreementExplanation, http.TraceIdentifier, cancellationToken);
        if (providerError is not null) return providerError;

        return Results.Ok(explained.Value with { ProviderState = providerState });
    }

    private static async Task<(string State, IResult? Error)> ProbeProviderAsync(
        IAdvisoryModelProvider? provider,
        string featureCode,
        string traceId,
        CancellationToken cancellationToken)
    {
        if (provider is null) return (M3AdvisoryRules.ProviderUnconfigured, null);
        try
        {
            var result = await provider.CompleteAsync(featureCode, cancellationToken);
            return result.Status switch
            {
                AdvisoryProviderStatus.Unavailable => (M3AdvisoryRules.ProviderUnconfigured, null),
                AdvisoryProviderStatus.Completed when AdvisoryNarrative.TryRead(result.StructuredJson, out _) => ("completed", null),
                AdvisoryProviderStatus.TimedOut => (M3AdvisoryRules.ProviderUnconfigured, Problem(503, "provider-timeout", "The advisory provider timed out.", traceId)),
                AdvisoryProviderStatus.Failed => (M3AdvisoryRules.ProviderUnconfigured, Problem(503, "provider-failed", "The advisory provider could not be used.", traceId)),
                _ => (M3AdvisoryRules.ProviderUnconfigured, Problem(400, "malformed-output", "The advisory provider returned malformed output.", traceId))
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return (M3AdvisoryRules.ProviderUnconfigured, Problem(503, "provider-failed", "The advisory provider could not be used.", traceId));
        }
        return explained.Succeeded
            ? Results.Ok(explained.Value)
            : Problem(412, explained.Failure ?? "stale-version", explained.Message, http.TraceIdentifier);
    }

    private static IResult MapOutcome(AgreementOperationOutcome outcome, string traceId, int createdStatus = StatusCodes.Status200OK)
    {
        if (!outcome.Succeeded || outcome.Agreement is null || outcome.Snapshot is null)
        {
            var status = outcome.Failure switch
            {
                AgreementLifecycleFailures.Unauthenticated => 401,
                AgreementLifecycleFailures.WrongRole => 403,
                AgreementLifecycleFailures.NotFound or AgreementLifecycleFailures.NotOwner => 404,
                AgreementLifecycleFailures.StaleVersion => 412,
                AgreementLifecycleFailures.DuplicateSelection
                    or AgreementLifecycleFailures.NotSubmitted
                    or AgreementLifecycleFailures.OneSided
                    or AgreementLifecycleFailures.AlreadyActive
                    or "invalid-transition" => 409,
                    or AgreementLifecycleFailures.AlreadyActive => 409,
                _ => 400
            };
            return Problem(status, outcome.Failure ?? "unavailable", outcome.Message, traceId);
        }

        var agreement = outcome.Agreement;
        var payload = new
        {
            agreementId = agreement.Id,
            agreementNumber = agreement.ContractRefNo,
            projectId = agreement.ProjectId,
            quotationId = agreement.QuotationId,
            quotationVersion = agreement.QuotationVersion,
            organisationId = agreement.OrgId,
            ownerUserId = agreement.OwnerUserId,
            version = agreement.AgreementVersion,
            fingerprint = outcome.Snapshot.Fingerprint,
            agreedContractSumMinorUnits = agreement.AgreedContractSumMinorUnits.ToString(CultureInfo.InvariantCulture),
            retentionPct = agreement.RetentionPct,
            defectLiabilityMonths = agreement.DefectLiabilityMonths,
            status = agreement.Status,
            ownerConfirmed = agreement.OwnerSigned,
            ownerConfirmedByUserId = agreement.OwnerConfirmedByUserId,
            ownerConfirmedAt = agreement.OwnerSignedAt,
            contractorConfirmed = agreement.ContractorSigned,
            contractorConfirmedByUserId = agreement.ContractorConfirmedByUserId,
            contractorConfirmedAt = agreement.ContractorSignedAt,
            legalSignatureApproved = AgreementLifecyclePolicy.LegalSignatureApproved,
            confirmationAction = AgreementLifecyclePolicy.ConfirmationAction,
            isProjectActivated = outcome.ProjectActivated,
            activatedAt = agreement.ActivatedAt,
            rowVersion = agreement.RowVersion.ToString(CultureInfo.InvariantCulture),
            etag = M2Preconditions.StrongETag(agreement.RowVersion),
            activationEvent = outcome.ActivationEvent is null ? null : new
            {
                outcome.ActivationEvent.EventId,
                outcome.ActivationEvent.SchemaVersion,
                outcome.ActivationEvent.ProjectId,
                outcome.ActivationEvent.AgreementId,
                outcome.ActivationEvent.AgreementVersion,
                outcome.ActivationEvent.QuotationId,
                outcome.ActivationEvent.QuotationVersion,
                outcome.ActivationEvent.OccurredAt
            },
            confirmations = outcome.Confirmations
        };

        return new M3EtagResult(createdStatus, payload, M2Preconditions.StrongETag(agreement.RowVersion));
    }

    private static IResult Problem(int status, string code, string detail, string traceId) =>
        new M3EtagResult(status, new ApiProblem
        {
            Title = status switch { 401 => "Unauthorized", 403 => "Forbidden", 404 => "Not Found", 409 => "Conflict", 412 => "Precondition Failed", _ => "Bad Request" },
            Status = status,
            Code = code,
            Detail = detail,
            TraceId = string.IsNullOrWhiteSpace(traceId) ? "unassigned" : traceId
        }, null, ApiProblem.MediaType);

    private static async Task<T?> ReadJsonAsync<T>(HttpRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (request.ContentLength is 0) return default;
            return await JsonSerializer.DeserializeAsync<T>(request.Body, Json, cancellationToken);
        }
        catch (JsonException)
        {
            return default;
        }
    }

    private sealed class M3EtagResult(int statusCode, object body, string? etag, string contentType = "application/json") : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            if (!string.IsNullOrWhiteSpace(etag)) httpContext.Response.Headers.ETag = etag;
            httpContext.Response.StatusCode = statusCode;
            httpContext.Response.ContentType = contentType;
            await JsonSerializer.SerializeAsync(httpContext.Response.Body, body, body.GetType(), Json, httpContext.RequestAborted);
        }
    }
}
