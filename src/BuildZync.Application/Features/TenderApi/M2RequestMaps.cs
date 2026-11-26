using System.Globalization;
using BuildZync.Application.Identity;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Features.TenderApi;

public static class M2RequestMaps
{
    public const bool RejectPastSubmissionDeadline = false;

    public const bool QuotationRequiresAcceptedInvitation = false;

    public static M2Mapped<DraftCreateInput> CreateDraft(OwnerProjectWriteRequest? request) =>
        Draft(request, static (title, district, location, projectType, projectId, ownerId) =>
            new DraftCreateInput(title, district, location, projectType, projectId, ownerId));

    public static M2Mapped<DraftEditInput> EditDraft(OwnerProjectWriteRequest? request) =>
        Draft(request, static (title, district, location, projectType, projectId, ownerId) =>
            new DraftEditInput(title, district, location, projectType, projectId, ownerId));

    public static M2Mapped<ContractorDirectoryFilter> DirectoryQuery(IReadOnlyDictionary<string, string?>? query)
    {
        if (query is not null)
        {
            foreach (var key in query.Keys)
            {
                if (string.Equals(key, "page", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "pageSize", StringComparison.OrdinalIgnoreCase))
                {
                    return M2Mapped<ContractorDirectoryFilter>.Reject("pagination-unsupported");
                }

                if (!string.Equals(key, "district", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(key, "cidaGrade", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(key, "category", StringComparison.OrdinalIgnoreCase))
                {
                    return M2Mapped<ContractorDirectoryFilter>.Reject("search-unsupported");
                }
            }
        }

        string? Value(string name) =>
            query?.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

        return Directory(new ContractorDirectoryQuery
        {
            District = Value("district"),
            CidaGrade = Value("cidaGrade"),
            Category = Value("category")
        });
    }

    public static M2Mapped<ContractorDirectoryFilter> Directory(ContractorDirectoryQuery? query)
    {
        if (!string.IsNullOrWhiteSpace(query?.Search)
            || !string.IsNullOrWhiteSpace(query?.Specialization)
            || query?.SavedOnly is not null)
        {
            return M2Mapped<ContractorDirectoryFilter>.Reject("search-unsupported");
        }

        if (query?.Page is not null || query?.PageSize is not null)
        {
            return M2Mapped<ContractorDirectoryFilter>.Reject("pagination-unsupported");
        }

        return M2Mapped<ContractorDirectoryFilter>.Accept(
            new ContractorDirectoryFilter(query?.District, query?.CidaGrade, query?.Category));
    }

    public static M2Mapped<InvitationIssueInput> Issue(string projectId, TenderIssueRequest? request)
    {
        if (request is null)
        {
            return M2Mapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return M2Mapped<InvitationIssueInput>.Reject("client-project-id-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.OwnerUserId))
        {
            return M2Mapped<InvitationIssueInput>.Reject("client-owner-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return M2Mapped<InvitationIssueInput>.Reject("idempotency-unsupported");
        }

        if (request.DiscloseBudget == true)
        {
            return M2Mapped<InvitationIssueInput>.Reject("budget-unsupported");
        }

        if (request.Mode is not (InvitationKinds.DirectQuotation or InvitationKinds.Competitive))
        {
            return M2Mapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        if (!TryDate(request.SubmissionDeadline, out var deadline))
        {
            return M2Mapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        return M2Mapped<InvitationIssueInput>.Accept(new InvitationIssueInput(
            projectId,
            request.Mode,
            request.ContractorOrgIds,
            deadline,
            null,
            null));
    }

    public static M2Mapped<InvitationResponseInput> Decline(string invitationId, TenderDeclineRequest? request)
    {
        if (!string.IsNullOrWhiteSpace(request?.ReasonCode))
        {
            return M2Mapped<InvitationResponseInput>.Reject("reason-code-unsupported");
        }

        if (!string.IsNullOrWhiteSpace(request?.OrganisationId))
        {
            return M2Mapped<InvitationResponseInput>.Reject("client-organisation-rejected");
        }

        return M2Mapped<InvitationResponseInput>.Accept(new InvitationResponseInput(
            invitationId,
            InvitationDecisions.Decline,
            request?.Explanation,
            null));
    }

    public static M2Mapped<InvitationResponseInput> Accept(string invitationId, TenderAcceptRequest? request)
    {
        if (!string.IsNullOrWhiteSpace(request?.OrganisationId))
        {
            return M2Mapped<InvitationResponseInput>.Reject("client-organisation-rejected");
        }

        return M2Mapped<InvitationResponseInput>.Accept(new InvitationResponseInput(
            invitationId,
            InvitationDecisions.Accept,
            null,
            null));
    }

    public static M2Mapped<QuotationDraftInput> Quotation(string invitationId, QuotationWriteRequest? request)
    {
        if (request is null)
        {
            return M2Mapped<QuotationDraftInput>.Reject("invalid-metadata");
        }

        if (request.EstimatedDurationDays is not null)
        {
            return M2Mapped<QuotationDraftInput>.Reject("duration-unit-unsupported");
        }

        if (!string.IsNullOrWhiteSpace(request.OrganisationId))
        {
            return M2Mapped<QuotationDraftInput>.Reject("client-organisation-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return M2Mapped<QuotationDraftInput>.Reject("client-project-rejected");
        }

        DateOnly? start = null;
        DateOnly? completion = null;
        if (request.ProposedStartDate is not null && !TryDate(request.ProposedStartDate, out start))
        {
            return M2Mapped<QuotationDraftInput>.Reject("invalid-metadata");
        }

        if (request.EstimatedCompletionDate is not null && !TryDate(request.EstimatedCompletionDate, out completion))
        {
            return M2Mapped<QuotationDraftInput>.Reject("invalid-metadata");
        }

        var lines = request.BoqLines?.Select(line => new QuotationLineInput(
            line.ItemCode,
            line.Description,
            line.Unit,
            line.Quantity,
            line.RateMinorUnits,
            line.AmountMinorUnits,
            line.IsOptional,
            line.SortOrder)).ToArray();

        return M2Mapped<QuotationDraftInput>.Accept(new QuotationDraftInput(
            invitationId,
            null,
            null,
            request.ProposedDurationMonths,
            request.PaymentTermsText,
            request.ValidityDays,
            start,
            completion,
            lines));
    }

    public static bool SessionCanOwn(ActorContext? actor, string? clientOrganisationId) =>
        M2ActorRules.IsAuthenticated(actor)
        && string.IsNullOrWhiteSpace(clientOrganisationId)
        && !M2ActorRules.TrustActorOrganisationId;

    private static M2Mapped<T> Draft<T>(
        OwnerProjectWriteRequest? request,
        Func<string?, string?, string?, string?, string?, string?, T> create)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.Title)
            || string.IsNullOrWhiteSpace(request.District)
            || string.IsNullOrWhiteSpace(request.Location)
            || string.IsNullOrWhiteSpace(request.ProjectType))
        {
            return M2Mapped<T>.Reject("invalid-metadata");
        }

        var unpersisted = UnpersistedDraftFields(request);
        if (unpersisted.Count > 0)
        {
            return M2Mapped<T>.Reject("field-not-persisted", string.Join(",", unpersisted));
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return M2Mapped<T>.Reject("client-project-id-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.OwnerUserId))
        {
            return M2Mapped<T>.Reject("client-owner-rejected");
        }

        return M2Mapped<T>.Accept(create(
            request.Title.Trim(),
            request.District.Trim(),
            request.Location.Trim(),
            request.ProjectType.Trim(),
            null,
            null));
    }

    public static IReadOnlyList<string> UnpersistedDraftFields(OwnerProjectWriteRequest request)
    {
        var names = new List<string>();
        if (!string.IsNullOrWhiteSpace(request.BudgetMinorUnits)) names.Add("budgetMinorUnits");
        if (request.RequestedHandoverMonths is not null) names.Add("requestedHandoverMonths");
        if (!string.IsNullOrWhiteSpace(request.ScopeDescription)) names.Add("scopeDescription");
        if (request.EstimatedAreaSqFt is not null) names.Add("estimatedAreaSqFt");
        if (!string.IsNullOrWhiteSpace(request.FinishTier)) names.Add("finishTier");
        if (!string.IsNullOrWhiteSpace(request.CoverPhotoAsset)) names.Add("coverPhotoAsset");
        if (request.Attachments is { Count: > 0 }) names.Add("attachments");
        return names;
    }

    private static bool TryDate(string? wire, out DateOnly? date)
    {
        date = null;
        if (string.IsNullOrWhiteSpace(wire))
        {
            return false;
        }

        if (!DateOnly.TryParseExact(wire.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            return false;
        }

        date = parsed;
        return true;
    }
}

public sealed record M2Mapped<T>(bool Accepted, string? Failure, T? Value, string? Detail = null)
{
    public static M2Mapped<T> Accept(T value) => new(true, null, value);

    public static M2Mapped<T> Reject(string failure, string? detail = null) => new(false, failure, default, detail);
}
