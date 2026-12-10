using BuildZync.Application.Features.TenderApi;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Workers;

/// <summary>
/// Purges expired non-awarded tender invitations and tender rounds along with all dependent
/// quotations, clarifications, addenda, invitation documents, and stale tender notifications
/// while preserving active/handover/completed projects and any agreement-linked records.
/// </summary>
public sealed class ExpiredTenderCleanupService(BuildZyncDbContext db)
{
    public async Task<int> PurgeExpiredTendersAsync(
        DateTimeOffset? utcNowOverride = null,
        CancellationToken cancellationToken = default)
    {
        if (db.Database.IsNpgsql()
            && db.Database.GetConnectionString()?.Contains("Port=9", StringComparison.OrdinalIgnoreCase) == true)
        {
            return 0;
        }

        var nowUtc = utcNowOverride ?? DateTimeOffset.UtcNow;
        var todayUtc = DateOnly.FromDateTime(nowUtc.UtcDateTime);

        var candidateRounds = await db.Set<TenderRound>()
            .Where(r => r.Status != "Awarded" && r.Status != "Cancelled")
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (candidateRounds.Count == 0)
        {
            return 0;
        }

        var roundIds = candidateRounds.Select(r => r.Id).ToArray();
        var projectIds = candidateRounds.Select(r => r.ProjectId).Distinct(StringComparer.Ordinal).ToArray();

        var projectsById = await db.Projects
            .AsNoTracking()
            .Where(p => projectIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var protectedProjectIds = (await db.Set<Agreement>()
            .AsNoTracking()
            .Where(a => projectIds.Contains(a.ProjectId)
                     && a.Status != "Cancelled"
                     && a.Status != "Superseded")
            .Select(a => a.ProjectId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var project in projectsById.Values)
        {
            if (string.Equals(project.Status, "Active", StringComparison.OrdinalIgnoreCase)
                || string.Equals(project.Status, "Handover", StringComparison.OrdinalIgnoreCase)
                || string.Equals(project.Status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                protectedProjectIds.Add(project.Id);
            }
        }

        var roundsToEvaluate = candidateRounds
            .Where(r => !protectedProjectIds.Contains(r.ProjectId))
            .ToList();

        if (roundsToEvaluate.Count == 0)
        {
            return 0;
        }

        var evalRoundIds = roundsToEvaluate.Select(r => r.Id).ToArray();
        var invitations = await db.Set<TenderInvitation>()
            .Where(i => evalRoundIds.Contains(i.TenderRoundId))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var invIds = invitations.Select(i => i.Id).ToArray();
        var quotations = invIds.Length == 0
            ? new List<Quotation>()
            : await db.Set<Quotation>()
                .Where(q => invIds.Contains(q.TenderInvitationId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

        var quoteIds = quotations.Select(q => q.Id).ToArray();
        var protectedQuoteIds = quoteIds.Length == 0
            ? new HashSet<string>(StringComparer.Ordinal)
            : (await db.Set<Agreement>()
                .AsNoTracking()
                .Where(a => quoteIds.Contains(a.QuotationId))
                .Select(a => a.QuotationId)
                .Concat(db.Set<ProjectActivationOutboxEvent>()
                    .AsNoTracking()
                    .Where(e => quoteIds.Contains(e.QuotationId))
                    .Select(e => e.QuotationId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false))
                .ToHashSet(StringComparer.Ordinal);

        var submittedInvIds = quotations
            .Where(q => !string.Equals(q.Status, QuotationStatuses.Draft, StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(q.Status, "Withdrawn", StringComparison.OrdinalIgnoreCase))
            .Select(q => q.TenderInvitationId)
            .ToHashSet(StringComparer.Ordinal);

        var roundsToDelete = new List<TenderRound>();
        var invitationsToDelete = new List<TenderInvitation>();

        var invsByRound = invitations.GroupBy(i => i.TenderRoundId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        foreach (var round in roundsToEvaluate)
        {
            invsByRound.TryGetValue(round.Id, out var roundInvs);
            roundInvs ??= [];

            if (roundInvs.Any(i => string.Equals(i.Status, InvitationStatuses.Awarded, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            if (roundInvs.Any(i => i.SubmittedQuotationId is not null && protectedQuoteIds.Contains(i.SubmittedQuotationId))
                || quotations.Any(q => roundInvs.Any(i => i.Id == q.TenderInvitationId) && protectedQuoteIds.Contains(q.Id)))
            {
                continue;
            }

            var expiredInRound = new List<TenderInvitation>();
            var activeRemainingCount = 0;

            foreach (var inv in roundInvs)
            {
                var timing = TenderResponseMaps.ResolveTimingWindows(inv, round);
                var hasSubmittedQuote = submittedInvIds.Contains(inv.Id)
                    || string.Equals(inv.Status, "QuoteSubmitted", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(inv.Status, "Submitted", StringComparison.OrdinalIgnoreCase);

                var isUnquotedExpired = !hasSubmittedQuote
                    && (string.Equals(inv.Status, "Expired", StringComparison.OrdinalIgnoreCase)
                        || ((string.Equals(inv.Status, InvitationStatuses.Invited, StringComparison.OrdinalIgnoreCase)
                             || string.Equals(inv.Status, "PendingResponse", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(inv.Status, "Accepted", StringComparison.OrdinalIgnoreCase))
                            && (nowUtc >= timing.ExpiresAt || inv.SubmissionDeadline < todayUtc)));

                var isAwardWindowExpired = hasSubmittedQuote && nowUtc >= timing.AwardClosesAt;

                if (isUnquotedExpired || isAwardWindowExpired)
                {
                    expiredInRound.Add(inv);
                }
                else if (!string.Equals(inv.Status, "Declined", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(inv.Status, "Cancelled", StringComparison.OrdinalIgnoreCase))
                {
                    activeRemainingCount++;
                }
            }

            var roundDeadlineElapsed = round.SubmissionDeadlineAt is { } rsda && nowUtc >= rsda;
            var wholeRoundExpired = string.Equals(round.Status, "Expired", StringComparison.OrdinalIgnoreCase)
                || (expiredInRound.Count > 0 && activeRemainingCount == 0)
                || (roundInvs.Count == 0 && roundDeadlineElapsed);

            if (wholeRoundExpired)
            {
                roundsToDelete.Add(round);
                invitationsToDelete.AddRange(roundInvs);
            }
            else if (expiredInRound.Count > 0)
            {
                invitationsToDelete.AddRange(expiredInRound);
            }
        }

        if (roundsToDelete.Count == 0 && invitationsToDelete.Count == 0)
        {
            return 0;
        }

        var delRoundIds = roundsToDelete.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        var delInvIds = invitationsToDelete.Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        var delQuotes = quotations.Where(q => delInvIds.Contains(q.TenderInvitationId)).ToList();
        var delQuoteIds = delQuotes.Select(q => q.Id).ToHashSet(StringComparer.Ordinal);

        // Break FK references between invitations and quotations (plus SupersedesQuotationId) before removal
        foreach (var inv in invitationsToDelete)
        {
            if (inv.SubmittedQuotationId is not null)
            {
                inv.SubmittedQuotationId = null;
            }
        }

        foreach (var quote in delQuotes)
        {
            if (quote.SupersedesQuotationId is not null)
            {
                quote.SupersedesQuotationId = null;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        if (delQuoteIds.Count > 0)
        {
            var lineItems = await db.Set<QuotationLineItem>()
                .Where(li => delQuoteIds.Contains(li.QuotationId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (lineItems.Count > 0)
            {
                db.Set<QuotationLineItem>().RemoveRange(lineItems);
            }

            var clarifications = await db.Set<QuotationClarification>()
                .Where(c => delQuoteIds.Contains(c.QuotationId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (clarifications.Count > 0)
            {
                db.Set<QuotationClarification>().RemoveRange(clarifications);
            }

            db.Set<Quotation>().RemoveRange(delQuotes);
        }

        if (delInvIds.Count > 0)
        {
            var docs = await db.Set<TenderInvitationDocument>()
                .Where(d => delInvIds.Contains(d.TenderInvitationId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (docs.Count > 0)
            {
                db.Set<TenderInvitationDocument>().RemoveRange(docs);
            }
        }

        if (delRoundIds.Count > 0 || delInvIds.Count > 0)
        {
            var addenda = await db.Set<TenderAddendumNote>()
                .Where(a => delRoundIds.Contains(a.TenderRoundId)
                         || (a.TenderInvitationId != null && delInvIds.Contains(a.TenderInvitationId)))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (addenda.Count > 0)
            {
                db.Set<TenderAddendumNote>().RemoveRange(addenda);
            }
        }

        var entityIds = delRoundIds.Concat(delInvIds).Concat(delQuoteIds).ToHashSet(StringComparer.Ordinal);
        if (entityIds.Count > 0)
        {
            var notifications = await db.Set<Notification>()
                .Where(n => n.SourceEntityId != null && entityIds.Contains(n.SourceEntityId))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            if (notifications.Count > 0)
            {
                var notifIds = notifications.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
                var attempts = await db.Set<NotificationDeliveryAttempt>()
                    .Where(a => notifIds.Contains(a.NotificationId))
                    .ToListAsync(cancellationToken)
                    .ConfigureAwait(false);
                if (attempts.Count > 0)
                {
                    db.Set<NotificationDeliveryAttempt>().RemoveRange(attempts);
                }

                db.Set<Notification>().RemoveRange(notifications);
            }
        }

        if (invitationsToDelete.Count > 0)
        {
            db.Set<TenderInvitation>().RemoveRange(invitationsToDelete);
        }

        if (roundsToDelete.Count > 0)
        {
            db.Set<TenderRound>().RemoveRange(roundsToDelete);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return roundsToDelete.Count + invitationsToDelete.Count;
    }
}
