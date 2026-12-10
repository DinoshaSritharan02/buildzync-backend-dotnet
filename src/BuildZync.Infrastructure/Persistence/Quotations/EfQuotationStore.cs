using System.Data;
using BuildZync.Application.Features.Quotations;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Shared;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Quotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BuildZync.Infrastructure.Persistence.Quotations;

public sealed class EfQuotationStore(BuildZyncDbContext db) : IQuotationStore
{
    public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
        db.Set<TenderInvitation>().AsNoTracking()
            .FirstOrDefaultAsync(invitation => invitation.Id == invitationId, cancellationToken);

    public async Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(
        string userId,
        CancellationToken cancellationToken) =>
        await db.Set<OrganisationMembership>().AsNoTracking()
            .Where(membership => membership.UserId == userId)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Quotation>> ListForInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
        await db.Set<Quotation>().AsNoTracking()
            .Where(quotation => quotation.TenderInvitationId == invitationId)
            .ToListAsync(cancellationToken);

    public Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
        db.Set<Quotation>().AsNoTracking()
            .FirstOrDefaultAsync(quotation => quotation.Id == quotationId, cancellationToken);

    public async Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(string quotationId, CancellationToken cancellationToken) =>
        await db.Set<QuotationLineItem>().AsNoTracking()
            .Where(line => line.QuotationId == quotationId)
            .OrderBy(line => line.SortOrder)
            .ThenBy(line => line.Id)
            .ToListAsync(cancellationToken);

    public async Task<QuotationPersistenceResult> InsertAsync(
        Quotation quotation,
        IReadOnlyList<QuotationLineItem> lines,
        CancellationToken cancellationToken)
    {
        var isRelational = db.Database.IsRelational();
        await using var transaction = isRelational
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;
        if (isRelational)
        {
            await LockInvitationAsync(quotation.TenderInvitationId, cancellationToken);
        }
        if (await ConflictsAsync(quotation, cancellationToken))
        {
            return QuotationPersistenceResult.NotStored;
        }

        db.Set<Quotation>().Add(quotation);
        db.Set<QuotationLineItem>().AddRange(lines);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return QuotationPersistenceResult.Stored;
        }
        catch (DbUpdateException)
        {
            db.Entry(quotation).State = EntityState.Detached;
            foreach (var line in lines)
            {
                db.Entry(line).State = EntityState.Detached;
            }

            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            if (await ConflictsAsync(quotation, cancellationToken))
            {
                return QuotationPersistenceResult.NotStored;
            }

            throw;
        }
    }

    public async Task<bool> ReplaceDraftAsync(
        Quotation quotation,
        IReadOnlyList<QuotationLineItem> lines,
        long expectedRowVersion,
        CancellationToken cancellationToken)
    {
        var isRelational = db.Database.IsRelational();
        await using var transaction = isRelational
            ? await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;
        var current = await db.Set<Quotation>()
            .FirstOrDefaultAsync(existing => existing.Id == quotation.Id, cancellationToken);
        if (current is null
            || current.Status != QuotationStatuses.Draft
            || current.RowVersion != expectedRowVersion
            || current.ProjectId != quotation.ProjectId
            || current.TenderInvitationId != quotation.TenderInvitationId
            || current.OrgId != quotation.OrgId
            || current.VersionNo != quotation.VersionNo)
        {
            return false;
        }

        var existingLines = await db.Set<QuotationLineItem>()
            .Where(line => line.QuotationId == current.Id)
            .ToListAsync(cancellationToken);
        db.RemoveRange(existingLines);
        current.ProposedDurationMonths = quotation.ProposedDurationMonths;
        current.PaymentTermsText = quotation.PaymentTermsText;
        current.ValidityDays = quotation.ValidityDays;
        current.ProposedStartDate = quotation.ProposedStartDate;
        current.EstimatedCompletionDate = quotation.EstimatedCompletionDate;
        current.TotalBidMinorUnits = quotation.TotalBidMinorUnits;
        current.UpdatedAt = quotation.UpdatedAt;
        current.RowVersion = quotation.RowVersion;
        db.Set<QuotationLineItem>().AddRange(lines);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }
            return false;
        }
    }

    public async Task<bool> SubmitAsync(
        string quotationId,
        long expectedRowVersion,
        DateTimeOffset submittedAt,
        string submittedByUserId,
        CancellationToken cancellationToken)
    {
        var next = RecordVersion.RequireNext(expectedRowVersion);
        if (!db.Database.IsRelational())
        {
            var current = await db.Set<Quotation>()
                .FirstOrDefaultAsync(quotation => quotation.Id == quotationId
                    && quotation.Status == QuotationStatuses.Draft
                    && quotation.RowVersion == expectedRowVersion
                    && quotation.SubmittedAt == null,
                    cancellationToken);
            if (current is null)
            {
                return false;
            }

            current.Status = QuotationStatuses.Submitted;
            current.SubmittedAt = submittedAt;
            current.SubmittedByUserId = submittedByUserId;
            current.UpdatedAt = submittedAt;
            current.RowVersion = next;
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }

        var changed = await db.Set<Quotation>()
            .Where(quotation => quotation.Id == quotationId
                && quotation.Status == QuotationStatuses.Draft
                && quotation.RowVersion == expectedRowVersion
                && quotation.SubmittedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(quotation => quotation.Status, QuotationStatuses.Submitted)
                    .SetProperty(quotation => quotation.SubmittedAt, submittedAt)
                    .SetProperty(quotation => quotation.SubmittedByUserId, submittedByUserId)
                    .SetProperty(quotation => quotation.UpdatedAt, submittedAt)
                    .SetProperty(quotation => quotation.RowVersion, next),
                cancellationToken);
        return changed == 1;
    }

    private async Task LockInvitationAsync(string invitationId, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        if (connection.State != ConnectionState.Open)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = "SELECT id FROM tender_invitations WHERE id = @id FOR UPDATE";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = invitationId;
        command.Parameters.Add(parameter);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
        }
    }

    private Task<bool> ConflictsAsync(Quotation quotation, CancellationToken cancellationToken) =>
        db.Set<Quotation>().AsNoTracking().AnyAsync(
            existing => existing.Id == quotation.Id
                || existing.QuotationRefNo == quotation.QuotationRefNo
                || (existing.TenderInvitationId == quotation.TenderInvitationId && existing.VersionNo == quotation.VersionNo)
                || (existing.TenderInvitationId == quotation.TenderInvitationId && existing.Status == QuotationStatuses.Draft),
            cancellationToken);
}
