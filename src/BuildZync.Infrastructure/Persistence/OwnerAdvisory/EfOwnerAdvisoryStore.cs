using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.OwnerAdvisory;

public sealed class EfOwnerAdvisoryStore(BuildZyncDbContext db) : IOwnerAdvisoryStore
{
    public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
        db.Projects.AsNoTracking().FirstOrDefaultAsync(project => project.Id == projectId, cancellationToken);

    public async Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(CancellationToken cancellationToken) =>
        await db.Organisations.AsNoTracking().ToListAsync(cancellationToken);

    public Task<IReadOnlyList<ApprovedPriceReference>> ListApprovedPriceReferencesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovedPriceReference>>([]);
}
