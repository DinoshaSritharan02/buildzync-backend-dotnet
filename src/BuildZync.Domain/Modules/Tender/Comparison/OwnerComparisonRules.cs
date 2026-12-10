using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Modules.Tender.Comparison;

public static class OwnerComparisonRules
{
    public static OwnerComparisonOutcome Authorize(InvitationActor actor)
    {
        if (!actor.IsAuthenticated || string.IsNullOrWhiteSpace(actor.UserId))
        {
            return OwnerComparisonOutcome.Fail(ComparisonFailures.Unauthenticated, "Authentication is required.");
        }

        if (!string.Equals(actor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            return OwnerComparisonOutcome.Fail(ComparisonFailures.WrongRole, "This action is limited to the project owner.");
        }

        return OwnerComparisonOutcome.Ready(string.Empty, []);
    }

    /// <summary>
    /// Internal order is tender round id, then organisation id. That order is not a rank and is not a frozen contract.
    /// </summary>
    public static OwnerComparisonOutcome Compare(
        InvitationActor actor,
        Project? project,
        IReadOnlyList<TenderInvitation> invitations,
        IReadOnlyList<Quotation> quotations,
        IReadOnlyList<QuotationLineItem> lines,
        IReadOnlyList<Organisation> organisations,
        string? clientOwnerUserId)
    {
        var gate = Authorize(actor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(clientOwnerUserId))
        {
            return OwnerComparisonOutcome.Fail(
                ComparisonFailures.ClientOwnerRejected,
                "The owner is taken from the authenticated session.");
        }

        if (project is null || !string.Equals(project.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            return OwnerComparisonOutcome.Fail(ComparisonFailures.NotOwner, "The project is not available.");
        }

        var names = organisations.ToDictionary(organisation => organisation.Id, StringComparer.Ordinal);
        var bids = invitations
            .Where(invitation => string.Equals(invitation.ProjectId, project.Id, StringComparison.Ordinal))
            .OrderBy(invitation => invitation.TenderRoundId, StringComparer.Ordinal)
            .ThenBy(invitation => invitation.OrgId, StringComparer.Ordinal)
            .ThenBy(invitation => invitation.Id, StringComparer.Ordinal)
            .Select(invitation => ToBid(project.Id, invitation, quotations, lines, names))
            .ToArray();
        return OwnerComparisonOutcome.Ready(project.Id, bids);
    }

    public static OwnerQuotationDetailOutcome ReadSubmitted(
        InvitationActor actor,
        string? quotationId,
        Quotation? quotation,
        TenderInvitation? invitation,
        TenderRound? round,
        Project? project,
        IReadOnlyList<QuotationLineItem> lines,
        Organisation? organisation,
        string? clientOwnerUserId)
    {
        var gate = Authorize(actor);
        if (!gate.Succeeded)
        {
            return OwnerQuotationDetailOutcome.Fail(gate.Failure!, gate.Message);
        }

        if (!string.IsNullOrWhiteSpace(clientOwnerUserId))
        {
            return OwnerQuotationDetailOutcome.Fail(
                ComparisonFailures.ClientOwnerRejected,
                "The owner is taken from the authenticated session.");
        }

        if (!Linked(quotationId, quotation, invitation, round, project))
        {
            return OwnerQuotationDetailOutcome.Fail(ComparisonFailures.NotFound, "The quotation is not available.");
        }

        if (!string.Equals(project!.OwnerUserId, actor.UserId, StringComparison.Ordinal))
        {
            return OwnerQuotationDetailOutcome.Fail(ComparisonFailures.NotOwner, "The project is not available.");
        }

        if (!string.Equals(quotation!.Status, QuotationStatuses.Submitted, StringComparison.Ordinal)
            || quotation.SubmittedAt is null)
        {
            return OwnerQuotationDetailOutcome.Fail(ComparisonFailures.NotFound, "The quotation is not available.");
        }

        var bidLines = lines
            .Where(line => string.Equals(line.QuotationId, quotation.Id, StringComparison.Ordinal))
            .OrderBy(line => line.SortOrder)
            .ThenBy(line => line.Id, StringComparer.Ordinal)
            .Select(line => new ComparedLine(
                line.Id,
                line.ItemCode,
                line.Description,
                line.Unit,
                line.Quantity,
                line.RateMinorUnits,
                line.AmountMinorUnits,
                line.IsOptional,
                line.SortOrder))
            .ToArray();
        return OwnerQuotationDetailOutcome.Ready(project.Id, new ComparedBid(
            invitation!.Id,
            round!.Id,
            invitation.OrgId,
            organisation?.TradingName,
            organisation?.CidaGrade,
            true,
            quotation.Id,
            quotation.VersionNo,
            quotation.SubmittedAt,
            quotation.SubmittedByUserId,
            quotation.TotalBidMinorUnits,
            quotation.ProposedDurationMonths,
            quotation.ValidityDays,
            bidLines.Any(line => line.AmountMinorUnits is null),
            TotalsMatch(quotation.TotalBidMinorUnits, bidLines),
            bidLines));
    }

    private static bool Linked(
        string? quotationId,
        Quotation? quotation,
        TenderInvitation? invitation,
        TenderRound? round,
        Project? project) =>
        !string.IsNullOrWhiteSpace(quotationId)
        && quotation is not null
        && invitation is not null
        && round is not null
        && project is not null
        && string.Equals(quotation.Id, quotationId, StringComparison.Ordinal)
        && string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
        && string.Equals(invitation.TenderRoundId, round.Id, StringComparison.Ordinal)
        && string.Equals(quotation.ProjectId, invitation.ProjectId, StringComparison.Ordinal)
        && string.Equals(invitation.ProjectId, round.ProjectId, StringComparison.Ordinal)
        && string.Equals(round.ProjectId, project.Id, StringComparison.Ordinal)
        && string.Equals(quotation.OrgId, invitation.OrgId, StringComparison.Ordinal)
        && string.Equals(round.OwnerUserId, project.OwnerUserId, StringComparison.Ordinal);

    private static ComparedBid ToBid(
        string projectId,
        TenderInvitation invitation,
        IReadOnlyList<Quotation> quotations,
        IReadOnlyList<QuotationLineItem> lines,
        IReadOnlyDictionary<string, Organisation> organisations)
    {
        organisations.TryGetValue(invitation.OrgId, out var organisation);
        var latest = quotations
            .Where(quotation =>
                string.Equals(quotation.TenderInvitationId, invitation.Id, StringComparison.Ordinal)
                && string.Equals(quotation.ProjectId, projectId, StringComparison.Ordinal)
                && string.Equals(quotation.OrgId, invitation.OrgId, StringComparison.Ordinal)
                && string.Equals(quotation.Status, QuotationStatuses.Submitted, StringComparison.Ordinal)
                && quotation.SubmittedAt is not null)
            .OrderByDescending(quotation => quotation.VersionNo)
            .ThenByDescending(quotation => quotation.SubmittedAt)
            .ThenBy(quotation => quotation.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        if (latest is null)
        {
            return new ComparedBid(
                invitation.Id,
                invitation.TenderRoundId,
                invitation.OrgId,
                organisation?.TradingName,
                organisation?.CidaGrade,
                false,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                null,
                []);
        }

        var bidLines = lines
            .Where(line => string.Equals(line.QuotationId, latest.Id, StringComparison.Ordinal))
            .OrderBy(line => line.SortOrder)
            .ThenBy(line => line.Id, StringComparer.Ordinal)
            .Select(line => new ComparedLine(
                line.Id,
                line.ItemCode,
                line.Description,
                line.Unit,
                line.Quantity,
                line.RateMinorUnits,
                line.AmountMinorUnits,
                line.IsOptional,
                line.SortOrder))
            .ToArray();
        return new ComparedBid(
            invitation.Id,
            invitation.TenderRoundId,
            invitation.OrgId,
            organisation?.TradingName,
            organisation?.CidaGrade,
            true,
            latest.Id,
            latest.VersionNo,
            latest.SubmittedAt,
            latest.SubmittedByUserId,
            latest.TotalBidMinorUnits,
            latest.ProposedDurationMonths,
            latest.ValidityDays,
            bidLines.Any(line => line.AmountMinorUnits is null),
            TotalsMatch(latest.TotalBidMinorUnits, bidLines),
            bidLines);
    }

    private static bool TotalsMatch(long storedTotal, IReadOnlyList<ComparedLine> lines)
    {
        long sum = 0;
        foreach (var line in lines)
        {
            if (line.AmountMinorUnits is not long amount)
            {
                continue;
            }

            try
            {
                sum = checked(sum + amount);
            }
            catch (OverflowException)
            {
                return false;
            }
        }

        return sum == storedTotal;
    }
}
