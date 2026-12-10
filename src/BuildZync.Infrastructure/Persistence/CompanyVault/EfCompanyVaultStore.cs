using BuildZync.Application.Features.CompanyVault;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence.CompanyVault;

public sealed class EfCompanyVaultStore(BuildZyncDbContext db) : ICompanyVaultStore
{
    public async Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(
        string userId,
        CancellationToken cancellationToken) =>
        await db.Set<OrganisationMembership>().AsNoTracking()
            .Where(membership => membership.UserId == userId)
            .ToListAsync(cancellationToken);

    public Task<Organisation?> FindOrganisationAsync(string orgId, CancellationToken cancellationToken) =>
        db.Organisations.AsNoTracking().FirstOrDefaultAsync(organisation => organisation.Id == orgId, cancellationToken);

    public Task<CompanyAiVault?> FindActiveVaultAsync(string orgId, CancellationToken cancellationToken) =>
        db.Set<CompanyAiVault>().AsNoTracking()
            .FirstOrDefaultAsync(vault => vault.OrgId == orgId && vault.Status == "Active", cancellationToken);

    public async Task<IReadOnlyList<CompanyAiKnowledgeDoc>> ListDocumentsAsync(
        string orgId,
        string vaultId,
        CancellationToken cancellationToken) =>
        await db.Set<CompanyAiKnowledgeDoc>().AsNoTracking()
            .Where(document => document.OrgId == orgId && document.VaultId == vaultId)
            .ToListAsync(cancellationToken);

    public Task<FileAsset?> FindOwnFileAsync(string orgId, string fileAssetId, CancellationToken cancellationToken) =>
        db.Set<FileAsset>().AsNoTracking()
            .FirstOrDefaultAsync(asset => asset.Id == fileAssetId && asset.OrgId == orgId, cancellationToken);

    public async Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(
        string projectId,
        string orgId,
        CancellationToken cancellationToken) =>
        await db.Set<TenderInvitation>().AsNoTracking()
            .Where(invitation => invitation.ProjectId == projectId && invitation.OrgId == orgId)
            .ToListAsync(cancellationToken);

    public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
        db.Projects.AsNoTracking().FirstOrDefaultAsync(project => project.Id == projectId, cancellationToken);

    public Task<AiQuotaSnapshot?> ReadServerQuotaAsync(CancellationToken cancellationToken) =>
        Task.FromResult<AiQuotaSnapshot?>(null);
}
