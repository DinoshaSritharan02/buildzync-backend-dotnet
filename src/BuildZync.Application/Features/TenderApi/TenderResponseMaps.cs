using System.Globalization;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Features.TenderApi;

public static class TenderResponseMaps
{
    public static OwnerProjectDetail Project(Project project)
    {
        return new OwnerProjectDetail(
            project.Id,
            project.ProjectCode,
            project.Title,
            project.District,
            project.Location,
            project.ProjectType,
            project.Status,
            RequestedHandoverMonths: null,
            BaselineBudgetMinorUnits: Money(project.BaselineBudgetMinorUnits),
            project.RowVersion.ToString(CultureInfo.InvariantCulture),
            TenderPreconditions.StrongETag(project.RowVersion));
    }

    public static ContractorDirectoryResponse Directory(IReadOnlyList<ContractorPublicCard> cards) =>
        new(false, cards.Select(card => new ContractorDirectoryCard(
            card.OrganisationId,
            card.TradingName,
            card.CidaGrade,
            card.LocationSummary,
            card.ServiceCategories,
            card.ServiceDistricts,
            card.ExperienceYears,
            card.OnTimeRatePct,
            card.RatingAvg,
            card.ReviewCount,
            card.CompletedBuildsCount,
            card.Bio,
            card.ThumbnailUrl,
            card.CoverImageUrl,
            card.VerifiedScopeLabel,
            card.VerificationState,
            card.IsFeaturedOnLanding)).ToArray());

    public static TenderRoundReceipt Round(TenderRound round, IReadOnlyList<TenderInvitation> invitations) =>
        new(
            round.Id,
            round.ProjectId,
            round.Kind,
            round.Status,
            round.TargetBudgetDisclosed,
            invitations.Select(Invitation).ToArray());

    public static TenderInvitationItem Invitation(TenderInvitation invitation) =>
        new(
            invitation.Id,
            invitation.TenderRoundId,
            invitation.ProjectId,
            invitation.OrgId,
            invitation.Status,
            invitation.SubmissionDeadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            invitation.SubmittedQuotationId,
            invitation.DeclinedReason);

    public static QuotationDetail Quotation(Quotation quotation, IReadOnlyList<QuotationLineItem> lines) =>
        new(
            quotation.Id,
            quotation.TenderInvitationId,
            quotation.ProjectId,
            quotation.OrgId,
            quotation.Status,
            quotation.VersionNo,
            quotation.SupersedesQuotationId,
            quotation.TotalBidMinorUnits.ToString(CultureInfo.InvariantCulture),
            quotation.ProposedDurationMonths,
            quotation.ValidityDays,
            quotation.ProposedStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            quotation.EstimatedCompletionDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            quotation.SubmittedAt?.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
            quotation.SubmittedByUserId,
            quotation.RowVersion.ToString(CultureInfo.InvariantCulture),
            TenderPreconditions.StrongETag(quotation.RowVersion),
            lines.Select(Line).ToArray(),
            quotation.PaymentTermsText);

    public static TenderMapped<BidsComparisonResponse> Comparison(OwnerComparisonOutcome outcome, string? tenderRoundId)
    {
        if (!outcome.Succeeded || outcome.ProjectId is null || outcome.Bids is null)
        {
            return TenderMapped<BidsComparisonResponse>.Reject(outcome.Failure ?? "unavailable");
        }

        if (string.IsNullOrWhiteSpace(tenderRoundId))
        {
            return TenderMapped<BidsComparisonResponse>.Reject("tender-id-required");
        }

        var bids = outcome.Bids
            .Where(bid => string.Equals(bid.TenderRoundId, tenderRoundId, StringComparison.Ordinal))
            .Select(Bid)
            .ToArray();
        return TenderMapped<BidsComparisonResponse>.Accept(new BidsComparisonResponse(outcome.ProjectId, tenderRoundId, bids));
    }

    private static ComparedBidDetail Bid(ComparedBid bid) =>
        new(
            bid.InvitationId,
            bid.TenderRoundId,
            bid.OrganisationId,
            bid.TradingName,
            bid.CidaGrade,
            bid.SelectionReady,
            bid.QuotationId,
            bid.VersionNo,
            bid.SubmittedAt?.ToString("yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'", CultureInfo.InvariantCulture),
            Money(bid.TotalBidMinorUnits),
            bid.ProposedDurationMonths,
            bid.ValidityDays,
            bid.HasUnpricedLines,
            bid.Lines.Select(line => new QuotationLineDetail(
                line.LineId,
                line.ItemCode,
                line.Description,
                line.Unit,
                line.Quantity.ToString(CultureInfo.InvariantCulture),
                Money(line.RateMinorUnits),
                Money(line.AmountMinorUnits),
                line.IsOptional,
                line.SortOrder)).ToArray());

    private static QuotationLineDetail Line(QuotationLineItem line) =>
        new(
            line.Id,
            line.ItemCode,
            line.Description,
            line.Unit,
            line.Quantity.ToString(CultureInfo.InvariantCulture),
            Money(line.RateMinorUnits),
            Money(line.AmountMinorUnits),
            line.IsOptional,
            line.SortOrder);

    private static string? Money(long? minorUnits) =>
        minorUnits?.ToString(CultureInfo.InvariantCulture);
}
