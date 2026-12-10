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
            project.RequestedHandoverMonths,
            Money(project.BaselineBudgetMinorUnits),
            project.RowVersion.ToString(CultureInfo.InvariantCulture),
            TenderPreconditions.StrongETag(project.RowVersion),
            project.OwnerRequiredStartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            project.DraftReadinessPct);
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
            card.IsFeaturedOnLanding,
            card.VerificationTier,
            card.CidaRegNo,
            card.CidaSpecialty,
            card.CidaExpiresAt,
            card.IsCidaActive)).ToArray());

    public static (DateTimeOffset ExpiresAt, DateTimeOffset AwardClosesAt, int SubmissionWindowDays, int AwardWindowDays) ResolveTimingWindows(
        TenderInvitation invitation,
        TenderRound? round)
    {
        var hasExactDeadline = round?.SubmissionDeadlineAt is { } sda
            && sda > invitation.CreatedAt
            && (sda.TimeOfDay != TimeSpan.Zero || invitation.CreatedAt.UtcDateTime.TimeOfDay == TimeSpan.Zero);
        var expiresAt = hasExactDeadline
            ? round!.SubmissionDeadlineAt!.Value
            : new DateTimeOffset(invitation.SubmissionDeadline.ToDateTime(new TimeOnly(23, 59, 59)), TimeSpan.Zero);
        var submissionWindowDays = Math.Max(1, (int)Math.Round((expiresAt - invitation.CreatedAt).TotalDays));
        var awardWindowDays = invitation.ResponseDueAt is { } explicitDue && explicitDue > invitation.CreatedAt
            ? Math.Max(1, (int)Math.Round((explicitDue - invitation.CreatedAt).TotalDays))
            : Math.Max(submissionWindowDays, 10);
        var awardClosesAt = invitation.ResponseDueAt is { } rda && rda > invitation.CreatedAt
            ? rda
            : invitation.CreatedAt.AddDays(awardWindowDays);
        if (awardClosesAt < expiresAt)
        {
            awardClosesAt = expiresAt;
        }
        return (expiresAt, awardClosesAt, submissionWindowDays, awardWindowDays);
    }

    public static TenderRoundReceipt Round(TenderRound round, IReadOnlyList<TenderInvitation> invitations, bool hasAgreement = false)
    {
        var firstInv = invitations.FirstOrDefault();
        var timing = firstInv is not null ? ResolveTimingWindows(firstInv, round) : default;
        return new(
            round.Id,
            round.ProjectId,
            round.Kind,
            round.Status,
            round.TargetBudgetDisclosed,
            invitations.Select(inv => Invitation(inv, round)).ToArray(),
            firstInv is not null ? timing.SubmissionWindowDays : null,
            firstInv is not null ? timing.AwardWindowDays : null,
            firstInv is not null ? timing.ExpiresAt.ToString("O") : round.SubmissionDeadlineAt?.ToString("O"),
            firstInv is not null ? timing.AwardClosesAt.ToString("O") : null,
            hasAgreement);
    }

    public static TenderInvitationItem Invitation(TenderInvitation invitation) =>
        Invitation(invitation, round: null);

    public static TenderInvitationItem Invitation(TenderInvitation invitation, TenderRound? round)
    {
        var timing = ResolveTimingWindows(invitation, round);
        return new(
            invitation.Id,
            invitation.TenderRoundId,
            invitation.ProjectId,
            invitation.OrgId,
            invitation.Status,
            invitation.SubmissionDeadline.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            invitation.SubmittedQuotationId,
            invitation.DeclinedReason,
            timing.ExpiresAt.ToString("O"),
            timing.AwardClosesAt.ToString("O"),
            timing.SubmissionWindowDays,
            timing.AwardWindowDays);
    }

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
