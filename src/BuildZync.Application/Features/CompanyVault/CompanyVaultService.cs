using BuildZync.Application.Features.OwnerAdvisory;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Features.CompanyVault;

public interface ICompanyVaultStore
{
    Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken);

    Task<Organisation?> FindOrganisationAsync(string orgId, CancellationToken cancellationToken);

    Task<CompanyAiVault?> FindActiveVaultAsync(string orgId, CancellationToken cancellationToken);

    Task<IReadOnlyList<CompanyAiKnowledgeDoc>> ListDocumentsAsync(string orgId, string vaultId, CancellationToken cancellationToken);

    Task<FileAsset?> FindOwnFileAsync(string orgId, string fileAssetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(string projectId, string orgId, CancellationToken cancellationToken);

    Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken);

    Task<AiQuotaSnapshot?> ReadServerQuotaAsync(CancellationToken cancellationToken);
}

public interface IVaultChunkRetriever
{
    string Mode { get; }

    Task<VaultRetrievalBatch> RetrieveAsync(VaultRetrievalScope scope, CancellationToken cancellationToken);
}

public sealed class UnconfiguredEmbeddingRetriever : IVaultChunkRetriever
{
    public string Mode => "embedding-unconfigured";

    public Task<VaultRetrievalBatch> RetrieveAsync(VaultRetrievalScope scope, CancellationToken cancellationToken) =>
        Task.FromResult(new VaultRetrievalBatch(scope.OrgId, [], Mode));
}

public sealed class CompanyVaultService(
    ICompanyVaultStore store,
    IVaultChunkRetriever retriever,
    IAdvisoryModelProvider provider,
    IInvitationClock clock)
{
    public async Task<VaultQueryOutcome> QueryAsync(ActorContext? actor, VaultQueryInput input, CancellationToken cancellationToken)
    {
        var resolved = await ResolveAsync(actor, input.ClientOrganisationId, cancellationToken);
        if (resolved.Failure is not null)
        {
            return VaultQueryOutcome.Fail(resolved.Failure, resolved.Message!);
        }

        if (resolved.Quota.State == AdvisoryLabels.QuotaExceeded)
        {
            return VaultQueryOutcome.Fail(VaultFailures.QuotaExceeded, "The approved advisory quota is exhausted.");
        }

        var queried = await QueryOwnedAsync(resolved.OrgId!, input, resolved.Quota, cancellationToken);
        var chunkSnippets = queried.Citations is { Count: > 0 }
            ? string.Join("\n", queried.Citations.Take(6).Select(c => $"- [{c.ChunkId}] {c.Excerpt}"))
            : "No matching vault chunks retrieved.";
        var promptContext = $"Question: {input.Question}\nRetrieved organisation vault evidence:\n{chunkSnippets}";
        return await FinishAsync(
            queried,
            queried.Disposition,
            "ai-07-vault-query",
            promptContext,
            resolved.Quota,
            cancellationToken,
            queried.WithDisposition,
            VaultQueryOutcome.Fail);
    }

    public async Task<VaultIngestOutcome> PlanIngestionAsync(
        ActorContext? actor,
        VaultIngestInput input,
        CancellationToken cancellationToken)
    {
        var resolved = await ResolveAsync(actor, input.ClientOrganisationId, cancellationToken);
        if (resolved.Failure is not null)
        {
            return VaultIngestOutcome.Fail(resolved.Failure, resolved.Message!);
        }

        var vault = await store.FindActiveVaultAsync(resolved.OrgId!, cancellationToken);
        var documents = vault is null ? [] : await store.ListDocumentsAsync(resolved.OrgId!, vault.Id, cancellationToken);
        var asset = string.IsNullOrWhiteSpace(input.FileAssetId)
            ? null
            : await store.FindOwnFileAsync(resolved.OrgId!, input.FileAssetId, cancellationToken);
        return CompanyVaultRules.PlanIngestion(resolved.OrgId!, vault, documents, asset, input);
    }

    public async Task<BoqDraftOutcome> DraftBoqAsync(ActorContext? actor, BoqDraftInput input, CancellationToken cancellationToken)
    {
        var resolved = await ResolveAsync(actor, input.ClientOrganisationId, cancellationToken);
        if (resolved.Failure is not null)
        {
            return BoqDraftOutcome.Fail(resolved.Failure, resolved.Message!);
        }

        if (!string.IsNullOrWhiteSpace(input.ClientInvitationId))
        {
            return BoqDraftOutcome.Fail(VaultFailures.ClientInvitationRejected, "The invitation is taken from the stored tender.");
        }

        if (resolved.Quota.State == AdvisoryLabels.QuotaExceeded)
        {
            return BoqDraftOutcome.Fail(VaultFailures.QuotaExceeded, "The approved advisory quota is exhausted.");
        }

        if (string.IsNullOrWhiteSpace(input.ProjectId))
        {
            return BoqDraftOutcome.Fail(VaultFailures.NotAvailable, "The tender is not available.");
        }

        var invitations = (await store.ListInvitationsAsync(input.ProjectId, resolved.OrgId!, cancellationToken))
            .Where(i => i.Status is not ("Cancelled" or "Declined" or "Expired"))
            .OrderByDescending(i => i.CreatedAt)
            .ToArray();
        if (invitations.Length == 0)
        {
            return BoqDraftOutcome.Fail(VaultFailures.NotAvailable, "The tender is not available.");
        }

        var project = await store.FindProjectAsync(invitations[0].ProjectId, cancellationToken);
        VaultQueryOutcome? evidence = null;
        if (!string.IsNullOrWhiteSpace(input.Assumptions))
        {
            var queried = await QueryOwnedAsync(
                resolved.OrgId!,
                new VaultQueryInput(input.Assumptions, null, null, null),
                resolved.Quota,
                cancellationToken);
            evidence = queried.Succeeded ? queried : null;
        }

        var drafted = BoqDraftRules.Draft(resolved.OrgId!, project, invitations[0], evidence, input, resolved.Quota);
        var evidenceSnippets = evidence?.Citations is { Count: > 0 }
            ? string.Join("\n", evidence.Citations.Take(6).Select(c => $"- [{c.ChunkId}] {c.Excerpt}"))
            : "No vault rate excerpts matched.";
        var promptContext = $"Project: {project?.ProjectType} in {project?.District}; HandoverMonths={project?.RequestedHandoverMonths}; Notes={input.Assumptions}\nVault evidence:\n{evidenceSnippets}";
        return await FinishAsync(
            drafted,
            drafted.Disposition,
            "ai-08-boq-draft",
            promptContext,
            resolved.Quota,
            cancellationToken,
            drafted.WithDisposition,
            BoqDraftOutcome.Fail);
    }

    private async Task<VaultQueryOutcome> QueryOwnedAsync(
        string orgId,
        VaultQueryInput input,
        AiQuotaDecision quota,
        CancellationToken cancellationToken)
    {
        var vault = await store.FindActiveVaultAsync(orgId, cancellationToken);
        if (vault is null)
        {
            return VaultQueryOutcome.Fail(VaultFailures.NotAvailable, "The vault is not available.");
        }

        var documents = await store.ListDocumentsAsync(orgId, vault.Id, cancellationToken);
        IReadOnlySet<string>? documentIds = null;
        if (input.PermittedSourceIds is not null)
        {
            documentIds = input.PermittedSourceIds
                .Where(id => documents.Any(document =>
                    string.Equals(document.Id, id, StringComparison.Ordinal)
                    && string.Equals(document.OrgId, orgId, StringComparison.Ordinal)))
                .ToHashSet(StringComparer.Ordinal);
        }

        var batch = await retriever.RetrieveAsync(new VaultRetrievalScope(orgId, vault.Id, documentIds, input.Question), cancellationToken);
        return CompanyVaultRules.Query(orgId, vault, documents, batch, input, quota);
    }

    private async Task<ResolvedPm> ResolveAsync(
        ActorContext? actor,
        string? clientOrganisationId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        if (!string.IsNullOrWhiteSpace(clientOrganisationId)
            || !invitationActor.IsAuthenticated
            || !string.Equals(invitationActor.AccountCategory, AccountCategories.ContractorPm, StringComparison.Ordinal))
        {
            CompanyVaultRules.TryResolveOrg(invitationActor, [], [], clientOrganisationId, DateOnly.FromDateTime(clock.UtcNow.UtcDateTime), out _, out var denied, out var deniedMessage);
            return new ResolvedPm(null, AdvisorySafety.EvaluateQuota(null), denied, deniedMessage);
        }

        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var orgIds = PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships);
        var organisation = orgIds.Count == 1 ? await store.FindOrganisationAsync(orgIds[0], cancellationToken) : null;
        IReadOnlyList<Organisation> organisations = organisation is null ? [] : [organisation];
        if (!CompanyVaultRules.TryResolveOrg(
                invitationActor,
                memberships,
                organisations,
                null,
                DateOnly.FromDateTime(clock.UtcNow.UtcDateTime),
                out var orgId,
                out var failure,
                out var message))
        {
            return new ResolvedPm(null, AdvisorySafety.EvaluateQuota(null), failure, message);
        }

        var quota = AdvisorySafety.EvaluateQuota(await store.ReadServerQuotaAsync(cancellationToken));
        return new ResolvedPm(orgId, quota, null, null);
    }

    private async Task<T> FinishAsync<T>(
        T outcome,
        AdvisoryDisposition? disposition,
        string featureCode,
        string? promptContext,
        AiQuotaDecision quota,
        CancellationToken cancellationToken,
        Func<AdvisoryDisposition, T> apply,
        Func<string, string, T> fail)
        where T : class
    {
        if (disposition is null || quota.BlocksProvider)
        {
            return outcome;
        }

        AdvisoryProviderResult result;
        try
        {
            result = await provider.CompleteAsync(featureCode, promptContext, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return fail(VaultFailures.ProviderFailed, "The advisory provider could not be used.");
        }

        if (result.Status == AdvisoryProviderStatus.Unavailable)
        {
            return apply(disposition.WithProvider("unconfigured", null));
        }

        if (result.Status is AdvisoryProviderStatus.TimedOut)
        {
            return fail(VaultFailures.ProviderTimeout, "The advisory provider could not be used.");
        }

        if (result.Status is AdvisoryProviderStatus.Failed)
        {
            return fail(VaultFailures.ProviderFailed, "The advisory provider could not be used.");
        }

        if (result.Status == AdvisoryProviderStatus.Completed && AdvisoryNarrative.TryRead(result.StructuredJson, out var narrative))
        {
            return apply(disposition.WithProvider("completed", narrative));
        }

        return fail(VaultFailures.MalformedOutput, "The advisory provider could not be used.");
    }

    private static InvitationActor ToActor(ActorContext? actor) =>
        actor is null
            ? new InvitationActor(null, null, false)
            : new InvitationActor(actor.UserId, actor.Role switch
            {
                ActorRole.Owner => AccountCategories.ProjectOwner,
                ActorRole.ContractorPm => AccountCategories.ContractorPm,
                ActorRole.SiteSupervisor => AccountCategories.SiteSupervisor,
                ActorRole.PlatformAdmin => AccountCategories.PlatformAdmin,
                _ => "Unknown"
            }, true);

    private sealed record ResolvedPm(string? OrgId, AiQuotaDecision Quota, string? Failure, string? Message);
}
