using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.OwnerDrafts;

public sealed class EfOwnerDraftStore(BuildZyncDbContext context) : IOwnerDraftStore
{
    public Task<Project?> FindAsync(string projectId, CancellationToken cancellationToken) =>
        context.Projects.AsNoTracking().FirstOrDefaultAsync(project => project.Id == projectId, cancellationToken);

    public async Task<IReadOnlyList<Project>> ListByOwnerAsync(string ownerUserId, CancellationToken cancellationToken) =>
        await context.Projects.AsNoTracking()
            .Where(project => project.OwnerUserId == ownerUserId)
            .OrderByDescending(project => project.UpdatedAt)
            .ToListAsync(cancellationToken);

    public async Task<bool> InsertIfAbsentAsync(Project project, CancellationToken cancellationToken)
    {
        if (context.Projects.Local.Any(existing => existing.Id == project.Id)
            || await context.Projects.AsNoTracking().AnyAsync(existing => existing.Id == project.Id, cancellationToken))
        {
            return false;
        }

        context.Projects.Add(project);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException)
        {
            context.Entry(project).State = EntityState.Detached;
            var stored = await context.Projects.AsNoTracking()
                .AnyAsync(existing => existing.Id == project.Id, cancellationToken);
            if (stored)
            {
                return false;
            }

            throw;
        }
    }

    public async Task UpdateAsync(Project project, long originalRowVersion, CancellationToken cancellationToken)
    {
        var existing = await context.Projects.FirstOrDefaultAsync(row => row.Id == project.Id, cancellationToken);
        if (existing is null || existing.RowVersion != originalRowVersion)
        {
            throw new OwnerDraftConcurrencyConflictException();
        }

        existing.Title = project.Title;
        existing.District = project.District;
        existing.Location = project.Location;
        existing.ProjectType = project.ProjectType;
        existing.BaselineBudgetMinorUnits = project.BaselineBudgetMinorUnits;
        existing.RequestedHandoverMonths = project.RequestedHandoverMonths;
        existing.OwnerRequiredStartDate = project.OwnerRequiredStartDate;
        existing.DraftReadinessPct = project.DraftReadinessPct;
        existing.UpdatedAt = project.UpdatedAt;
        context.Entry(existing).Property(row => row.RowVersion).OriginalValue = originalRowVersion;
        existing.RowVersion = project.RowVersion;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new OwnerDraftConcurrencyConflictException();
        }
    }

    public async Task<bool> IsLockedByActiveTenderOrAgreementAsync(string projectId, CancellationToken cancellationToken)
    {
        var hasActiveRound = await context.Set<BuildZync.Domain.Modules.Tender.TenderRound>()
            .AsNoTracking()
            .AnyAsync(r => r.ProjectId == projectId && r.Status != "Cancelled", cancellationToken);
        if (hasActiveRound)
        {
            return true;
        }

        return await context.Set<BuildZync.Domain.Modules.Tender.Agreement>()
            .AsNoTracking()
            .AnyAsync(a => a.ProjectId == projectId && a.Status != "Cancelled" && a.Status != "Superseded", cancellationToken);
    }
}
