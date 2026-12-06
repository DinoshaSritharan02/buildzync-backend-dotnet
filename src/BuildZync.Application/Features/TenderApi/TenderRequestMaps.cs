using System.Globalization;
using BuildZync.Application.Identity;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Features.TenderApi;

public static class TenderRequestMaps
{
    public const bool RejectPastSubmissionDeadline = true;

    public const bool QuotationRequiresAcceptedInvitation = true;

    public static TenderMapped<DraftCreateInput> CreateDraft(OwnerProjectWriteRequest? request) =>
        Draft(request, static (title, district, location, projectType, projectId, ownerId, budget, months, startDate) =>
            new DraftCreateInput(title, district, location, projectType, projectId, ownerId, budget, months, startDate));

    public static TenderMapped<DraftEditInput> EditDraft(OwnerProjectWriteRequest? request) =>
        Draft(request, static (title, district, location, projectType, projectId, ownerId, budget, months, startDate) =>
            new DraftEditInput(title, district, location, projectType, projectId, ownerId, budget, months, startDate));

    public static TenderMapped<ContractorDirectoryFilter> DirectoryQuery(IReadOnlyDictionary<string, string?>? query)
    {
        if (query is not null)
        {
            foreach (var key in query.Keys)
            {
                if (string.Equals(key, "page", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(key, "pageSize", StringComparison.OrdinalIgnoreCase))
                {
                    return TenderMapped<ContractorDirectoryFilter>.Reject("pagination-unsupported");
                }

                if (!string.Equals(key, "district", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(key, "cidaGrade", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(key, "category", StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(key, "featuredOnly", StringComparison.OrdinalIgnoreCase))
                {
                    return TenderMapped<ContractorDirectoryFilter>.Reject("search-unsupported");
                }
            }
        }

        string? Value(string name) =>
            query?.FirstOrDefault(pair => string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase)).Value;

        var rawFeatured = Value("featuredOnly");
        bool? featuredOnly = null;
        if (!string.IsNullOrWhiteSpace(rawFeatured))
        {
            if (!bool.TryParse(rawFeatured.Trim(), out var parsedFeatured))
            {
                return TenderMapped<ContractorDirectoryFilter>.Reject("invalid-metadata");
            }
            featuredOnly = parsedFeatured;
        }

        return Directory(new ContractorDirectoryQuery
        {
            District = Value("district"),
            CidaGrade = Value("cidaGrade"),
            Category = Value("category"),
            FeaturedOnly = featuredOnly
        });
    }

    public static TenderMapped<ContractorDirectoryFilter> Directory(ContractorDirectoryQuery? query)
    {
        if (!string.IsNullOrWhiteSpace(query?.Search)
            || !string.IsNullOrWhiteSpace(query?.Specialization)
            || query?.SavedOnly is not null)
        {
            return TenderMapped<ContractorDirectoryFilter>.Reject("search-unsupported");
        }

        if (query?.Page is not null || query?.PageSize is not null)
        {
            return TenderMapped<ContractorDirectoryFilter>.Reject("pagination-unsupported");
        }

        return TenderMapped<ContractorDirectoryFilter>.Accept(
            new ContractorDirectoryFilter(
                query?.District,
                query?.CidaGrade,
                query?.Category,
                query?.FeaturedOnly == true));
    }

    public static TenderMapped<InvitationIssueInput> Issue(string projectId, TenderIssueRequest? request)
    {
        if (request is null)
        {
            return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return TenderMapped<InvitationIssueInput>.Reject("client-project-id-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.OwnerUserId))
        {
            return TenderMapped<InvitationIssueInput>.Reject("client-owner-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return TenderMapped<InvitationIssueInput>.Reject("idempotency-unsupported");
        }

        if (request.Mode is not (InvitationKinds.DirectQuotation or InvitationKinds.Competitive))
        {
            return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        if (request.SubmissionWindowDays is int swDays && swDays is < 1 or > 90)
        {
            return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        if (request.AwardWindowDays is int awDays && awDays is < 1 or > 180)
        {
            return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        DateOnly? deadline = null;
        if (!string.IsNullOrWhiteSpace(request.SubmissionDeadline))
        {
            if (!TryDate(request.SubmissionDeadline, out deadline) || deadline is null)
            {
                return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
            }
        }
        else if (request.SubmissionWindowDays is int windowDays)
        {
            deadline = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(windowDays));
        }

        if (deadline is null)
        {
            return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        if (RejectPastSubmissionDeadline && deadline.Value < DateOnly.FromDateTime(DateTime.UtcNow))
        {
            return TenderMapped<InvitationIssueInput>.Reject("invalid-metadata");
        }

        return TenderMapped<InvitationIssueInput>.Accept(new InvitationIssueInput(
            projectId,
            request.Mode,
            request.ContractorOrgIds,
            deadline,
            null,
            null,
            request.DiscloseBudget == true,
            request.SubmissionWindowDays,
            request.AwardWindowDays));
    }

    public static TenderMapped<InvitationResponseInput> Decline(string invitationId, TenderDeclineRequest? request)
    {
        if (!string.IsNullOrWhiteSpace(request?.OrganisationId))
        {
            return TenderMapped<InvitationResponseInput>.Reject("client-organisation-rejected");
        }

        return TenderMapped<InvitationResponseInput>.Accept(new InvitationResponseInput(
            invitationId,
            InvitationDecisions.Decline,
            request?.Explanation,
            null,
            request?.ReasonCode));
    }

    public static TenderMapped<InvitationResponseInput> Accept(string invitationId, TenderAcceptRequest? request)
    {
        if (request is not null)
        {
            return TenderMapped<InvitationResponseInput>.Reject("invalid-metadata");
        }

        return TenderMapped<InvitationResponseInput>.Accept(new InvitationResponseInput(
            invitationId,
            InvitationDecisions.Accept,
            null,
            null));
    }

    public static TenderMapped<QuotationDraftInput> Quotation(string invitationId, QuotationWriteRequest? request)
    {
        if (request is null)
        {
            return TenderMapped<QuotationDraftInput>.Reject("invalid-metadata");
        }

        if (request.EstimatedDurationDays is not null)
        {
            return TenderMapped<QuotationDraftInput>.Reject("duration-unit-unsupported");
        }

        if (!string.IsNullOrWhiteSpace(request.OrganisationId))
        {
            return TenderMapped<QuotationDraftInput>.Reject("client-organisation-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return TenderMapped<QuotationDraftInput>.Reject("client-project-rejected");
        }

        DateOnly? start = null;
        DateOnly? completion = null;
        if (request.ProposedStartDate is not null && !TryDate(request.ProposedStartDate, out start))
        {
            return TenderMapped<QuotationDraftInput>.Reject("invalid-metadata");
        }

        if (request.EstimatedCompletionDate is not null && !TryDate(request.EstimatedCompletionDate, out completion))
        {
            return TenderMapped<QuotationDraftInput>.Reject("invalid-metadata");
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

        return TenderMapped<QuotationDraftInput>.Accept(new QuotationDraftInput(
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
        TenderActorRules.IsAuthenticated(actor)
        && string.IsNullOrWhiteSpace(clientOrganisationId)
        && !TenderActorRules.TrustActorOrganisationId;

    private static TenderMapped<T> Draft<T>(
        OwnerProjectWriteRequest? request,
        Func<string?, string?, string?, string?, string?, string?, long?, int?, DateOnly?, T> create)
    {
        if (request is null
            || string.IsNullOrWhiteSpace(request.Title)
            || string.IsNullOrWhiteSpace(request.District)
            || string.IsNullOrWhiteSpace(request.Location)
            || string.IsNullOrWhiteSpace(request.ProjectType))
        {
            return TenderMapped<T>.Reject("invalid-metadata");
        }

        if (!string.IsNullOrWhiteSpace(request.ProjectId))
        {
            return TenderMapped<T>.Reject("client-project-id-rejected");
        }

        if (!string.IsNullOrWhiteSpace(request.OwnerUserId))
        {
            return TenderMapped<T>.Reject("client-owner-rejected");
        }

        long? parsedBudget = null;
        if (!string.IsNullOrWhiteSpace(request.BudgetMinorUnits))
        {
            if (!long.TryParse(request.BudgetMinorUnits.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var budgetVal)
                || budgetVal < 0)
            {
                return TenderMapped<T>.Reject("invalid-metadata", "budgetMinorUnits must be a non-negative integer.");
            }
            parsedBudget = budgetVal;
        }

        if (request.RequestedHandoverMonths is < 1 or > 120)
        {
            return TenderMapped<T>.Reject("invalid-metadata", "requestedHandoverMonths must be between 1 and 120.");
        }

        DateOnly? parsedStartDate = null;
        if (!string.IsNullOrWhiteSpace(request.TargetStartDate) && !TryDate(request.TargetStartDate, out parsedStartDate))
        {
            return TenderMapped<T>.Reject("invalid-metadata", "targetStartDate must be yyyy-MM-dd.");
        }

        return TenderMapped<T>.Accept(create(
            request.Title.Trim(),
            request.District.Trim(),
            request.Location.Trim(),
            request.ProjectType.Trim(),
            null,
            null,
            parsedBudget,
            request.RequestedHandoverMonths,
            parsedStartDate));
    }

    public static IReadOnlyList<string> UnpersistedDraftFields(OwnerProjectWriteRequest request) => [];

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

public sealed record TenderMapped<T>(bool Accepted, string? Failure, T? Value, string? Detail = null)
{
    public static TenderMapped<T> Accept(T value) => new(true, null, value);

    public static TenderMapped<T> Reject(string failure, string? detail = null) => new(false, failure, default, detail);
}
