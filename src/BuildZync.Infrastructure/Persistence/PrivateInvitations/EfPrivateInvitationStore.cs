using System.Data;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildZync.Infrastructure.Persistence.PrivateInvitations;

public sealed class EfPrivateInvitationStore(BuildZyncDbContext db) : IPrivateInvitationStore
{
    public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
        db.Projects.AsNoTracking().FirstOrDefaultAsync(project => project.Id == projectId, cancellationToken);

    public async Task<IReadOnlyList<Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken) =>
        await db.Organisations.AsNoTracking()
            .Where(organisation => organisation.VerificationState == ContractorVerificationStates.Verified)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Organisation>> FindOrganisationsAsync(
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken) =>
        await db.Organisations.AsNoTracking()
            .Where(organisation => organisationIds.Contains(organisation.Id))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<TenderInvitation>> ListProjectInvitationsAsync(
        string projectId,
        CancellationToken cancellationToken) =>
        await db.Set<TenderInvitation>().AsNoTracking()
            .Where(invitation => invitation.ProjectId == projectId)
            .ToListAsync(cancellationToken);

    public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
        db.Set<TenderInvitation>().AsNoTracking()
            .FirstOrDefaultAsync(invitation => invitation.Id == invitationId, cancellationToken);

    public async Task<IReadOnlyList<TenderInvitation>> ListInvitationsForOrganisationsAsync(
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken)
    {
        if (organisationIds.Count == 0)
        {
            return [];
        }

        return await db.Set<TenderInvitation>().AsNoTracking()
            .Where(invitation => organisationIds.Contains(invitation.OrgId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(
        string userId,
        CancellationToken cancellationToken) =>
        await db.Set<OrganisationMembership>().AsNoTracking()
            .Where(membership => membership.UserId == userId)
            .ToListAsync(cancellationToken);

    public Task<TenderInvitationDocument?> FindDocumentAsync(string documentId, CancellationToken cancellationToken) =>
        db.Set<TenderInvitationDocument>().AsNoTracking()
            .FirstOrDefaultAsync(document => document.Id == documentId, cancellationToken);

    public async Task<bool> CommitResponseAsync(
        TenderInvitation updated,
        string expectedStatus,
        CancellationToken cancellationToken)
    {
        var roundOpen = await db.Set<TenderRound>().AsNoTracking()
            .AnyAsync(r => r.Id == updated.TenderRoundId && r.Status == RoundStatuses.Open, cancellationToken);
        var hasAgreement = await db.Set<Agreement>().AsNoTracking()
            .AnyAsync(a => a.ProjectId == updated.ProjectId && a.Status != "Cancelled" && a.Status != "Superseded", cancellationToken);
        if (!roundOpen || hasAgreement)
        {
            return false;
        }

        if (!db.Database.IsRelational())
        {
            var current = await db.Set<TenderInvitation>()
                .FirstOrDefaultAsync(invitation => invitation.Id == updated.Id
                    && invitation.Status == expectedStatus
                    && invitation.SubmittedQuotationId == null
                    && invitation.ProjectId == updated.ProjectId
                    && invitation.TenderRoundId == updated.TenderRoundId
                    && invitation.OrgId == updated.OrgId,
                    cancellationToken);
            if (current is null)
            {
                return false;
            }

            current.Status = updated.Status;
            current.AcceptedAt = updated.AcceptedAt;
            current.DeclinedReason = updated.DeclinedReason;
            current.UpdatedAt = updated.UpdatedAt;
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }

        var changed = await db.Set<TenderInvitation>()
            .Where(invitation => invitation.Id == updated.Id
                && invitation.Status == expectedStatus
                && invitation.SubmittedQuotationId == null
                && invitation.ProjectId == updated.ProjectId
                && invitation.TenderRoundId == updated.TenderRoundId
                && invitation.OrgId == updated.OrgId)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(invitation => invitation.Status, updated.Status)
                    .SetProperty(invitation => invitation.AcceptedAt, updated.AcceptedAt)
                    .SetProperty(invitation => invitation.DeclinedReason, updated.DeclinedReason)
                    .SetProperty(invitation => invitation.UpdatedAt, updated.UpdatedAt),
                cancellationToken);
        return changed == 1;
    }

    public async Task<InvitationPersistenceResult> InsertRoundAsync(
        TenderRound round,
        IReadOnlyList<TenderInvitation> invitations,
        CancellationToken cancellationToken)
    {
        var invitationIds = invitations.Select(invitation => invitation.Id).ToArray();
        var tenderRefs = invitations.Select(invitation => invitation.TenderRefNo).ToArray();
        var organisationIds = invitations.Select(invitation => invitation.OrgId).ToArray();
        var isRelational = db.Database.IsRelational();
        await using var transaction = isRelational
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;
        if (isRelational)
        {
            await LockProjectAsync(round.ProjectId, cancellationToken);
        }
        if (await ProjectFirmTakenAsync(round.ProjectId, organisationIds, cancellationToken))
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return InvitationPersistenceResult.DuplicateFirm;
        }

        if (await RoundConflictsAsync(round.Id, invitationIds, tenderRefs, organisationIds, cancellationToken))
        {
            if (transaction is not null) await transaction.RollbackAsync(cancellationToken);
            return InvitationPersistenceResult.NotStored;
        }

        db.Set<TenderRound>().Add(round);
        db.Set<TenderInvitation>().AddRange(invitations);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return InvitationPersistenceResult.Stored;
        }
        catch (DbUpdateException)
        {
            db.Entry(round).State = EntityState.Detached;
            foreach (var invitation in invitations)
            {
                db.Entry(invitation).State = EntityState.Detached;
            }

            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            if (await ProjectFirmTakenAsync(round.ProjectId, organisationIds, cancellationToken))
            {
                return InvitationPersistenceResult.DuplicateFirm;
            }

            if (await RoundConflictsAsync(round.Id, invitationIds, tenderRefs, organisationIds, cancellationToken))
            {
                return InvitationPersistenceResult.NotStored;
            }

            throw;
        }
    }

    private async Task LockProjectAsync(string projectId, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT id FROM projects WHERE id = @id FOR UPDATE";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = projectId;
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
        }
    }

    private Task<bool> ProjectFirmTakenAsync(
        string projectId,
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken) =>
        db.Set<TenderInvitation>().AsNoTracking().AnyAsync(
            invitation => invitation.ProjectId == projectId
                && organisationIds.Contains(invitation.OrgId)
                && invitation.Status != "Cancelled"
                && invitation.Status != "Declined"
                && invitation.Status != "Expired",
            cancellationToken);

    private async Task<bool> RoundConflictsAsync(
        string roundId,
        IReadOnlyCollection<string> invitationIds,
        IReadOnlyCollection<string> tenderRefs,
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken)
    {
        if (await db.Set<TenderRound>().AsNoTracking().AnyAsync(existing => existing.Id == roundId, cancellationToken))
        {
            return true;
        }

        return await db.Set<TenderInvitation>().AsNoTracking().AnyAsync(
            existing => invitationIds.Contains(existing.Id)
                || tenderRefs.Contains(existing.TenderRefNo)
                || existing.TenderRoundId == roundId && organisationIds.Contains(existing.OrgId),
            cancellationToken);
    }
}
