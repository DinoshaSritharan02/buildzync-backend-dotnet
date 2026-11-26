using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.OwnerQuoteComparison;

public sealed class EfOwnerQuoteComparisonStore(BuildZyncDbContext db) : IOwnerQuoteComparisonStore
{
    public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
        db.Projects.AsNoTracking().FirstOrDefaultAsync(project => project.Id == projectId, cancellationToken);

    public Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
        db.Set<Quotation>().AsNoTracking().FirstOrDefaultAsync(quotation => quotation.Id == quotationId, cancellationToken);

    public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
        db.Set<TenderInvitation>().AsNoTracking()
            .FirstOrDefaultAsync(invitation => invitation.Id == invitationId, cancellationToken);

    public Task<TenderRound?> FindRoundAsync(string roundId, CancellationToken cancellationToken) =>
        db.Set<TenderRound>().AsNoTracking().FirstOrDefaultAsync(round => round.Id == roundId, cancellationToken);

    public async Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(
        string projectId,
        CancellationToken cancellationToken) =>
        await db.Set<TenderInvitation>().AsNoTracking()
            .Where(invitation => invitation.ProjectId == projectId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Quotation>> ListQuotationsAsync(
        IReadOnlyCollection<string> invitationIds,
        CancellationToken cancellationToken)
    {
        if (invitationIds.Count == 0)
        {
            return [];
        }

        return await db.Set<Quotation>().AsNoTracking()
            .Where(quotation => invitationIds.Contains(quotation.TenderInvitationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(
        IReadOnlyCollection<string> quotationIds,
        CancellationToken cancellationToken)
    {
        if (quotationIds.Count == 0)
        {
            return [];
        }

        return await db.Set<QuotationLineItem>().AsNoTracking()
            .Where(line => quotationIds.Contains(line.QuotationId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken)
    {
        if (organisationIds.Count == 0)
        {
            return [];
        }

        return await db.Organisations.AsNoTracking()
            .Where(organisation => organisationIds.Contains(organisation.Id))
            .ToListAsync(cancellationToken);
    }
}
