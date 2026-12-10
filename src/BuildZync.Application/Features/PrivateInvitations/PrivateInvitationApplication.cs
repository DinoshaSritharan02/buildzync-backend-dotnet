using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Features.PrivateInvitations;

public interface IPrivateInvitationStore
{
    Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Organisation>> FindOrganisationsAsync(
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TenderInvitation>> ListProjectInvitationsAsync(string projectId, CancellationToken cancellationToken);

    Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken);

    Task<IReadOnlyList<TenderInvitation>> ListInvitationsForOrganisationsAsync(
        IReadOnlyCollection<string> organisationIds,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken);

    /// <summary>
    /// Inserts the round and its invitations together.
    /// DuplicateFirm and NotStored both leave the existing rows unread.
    /// </summary>
    Task<InvitationPersistenceResult> InsertRoundAsync(
        TenderRound round,
        IReadOnlyList<TenderInvitation> invitations,
        CancellationToken cancellationToken);

    Task<TenderInvitationDocument?> FindDocumentAsync(string documentId, CancellationToken cancellationToken);

    /// <summary>
    /// Updates one invitation only while its stored status is still the expected status
    /// and it has no quotation. A false result means the committed row was not changed.
    /// </summary>
    Task<bool> CommitResponseAsync(
        TenderInvitation updated,
        string expectedStatus,
        CancellationToken cancellationToken);
}

public enum InvitationPersistenceResult
{
    Stored,
    DuplicateFirm,
    NotStored
}

public interface IInvitationClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemInvitationClock : IInvitationClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}

public sealed class PrivateInvitationApplicationService(
    IPrivateInvitationStore store,
    IPrivateInvitationIdGenerator ids,
    IInvitationClock clock)
{
    public async Task<PrivateInvitationOutcome> SearchDirectoryAsync(
        ContractorDirectoryFilter filter,
        CancellationToken cancellationToken)
    {
        var organisations = await store.ListVerifiedOrganisationsAsync(cancellationToken);
        return PrivateInvitationRules.Search(organisations, filter, DateOnly.FromDateTime(clock.UtcNow.UtcDateTime));
    }

    public async Task<PrivateInvitationOutcome> IssueAsync(
        ActorContext? actor,
        InvitationIssueInput input,
        CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var invitationActor = ToActor(actor);
        var gate = PrivateInvitationRules.AuthorizeOwner(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedOwnerUserId)
            || !string.IsNullOrWhiteSpace(input.ClientSuppliedProjectId))
        {
            return PrivateInvitationRules.Issue(invitationActor, null, [], [], input, ids, now);
        }

        var project = string.IsNullOrWhiteSpace(input.ProjectId)
            ? null
            : await store.FindProjectAsync(input.ProjectId, cancellationToken);
        var requested = (input.ContractorOrgIds ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => id!.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var organisations = requested.Length == 0
            ? []
            : await store.FindOrganisationsAsync(requested, cancellationToken);
        var existing = project is null
            ? []
            : await store.ListProjectInvitationsAsync(project.Id, cancellationToken);
        var issued = PrivateInvitationRules.Issue(
            invitationActor,
            project,
            organisations,
            existing,
            input,
            ids,
            now);
        if (!issued.Succeeded || issued.Round is null || issued.Invitations is null)
        {
            return issued;
        }

        var inserted = await store.InsertRoundAsync(issued.Round, issued.Invitations, cancellationToken);
        if (inserted == InvitationPersistenceResult.DuplicateFirm)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.DuplicateFirm,
                "That contractor already has an invitation for this project.");
        }

        if (inserted != InvitationPersistenceResult.Stored)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.IdConflict,
                "The invitation could not be stored.");
        }

        return issued;
    }

    public async Task<PrivateInvitationOutcome> ReadForOwnerAsync(
        ActorContext? actor,
        string projectId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = PrivateInvitationRules.AuthorizeOwner(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var project = await store.FindProjectAsync(projectId, cancellationToken);
        var invitations = project is null
            ? []
            : await store.ListProjectInvitationsAsync(project.Id, cancellationToken);
        return PrivateInvitationRules.ReadForOwner(invitationActor, project, invitations);
    }

    public async Task<PrivateInvitationOutcome> ReadOwnAsync(
        ActorContext? actor,
        string invitationId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = PrivateInvitationRules.AuthorizeContractorPm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var invitation = await store.FindInvitationAsync(invitationId, cancellationToken);
        var memberships = actor is null
            ? []
            : await store.ListMembershipsAsync(actor.UserId, cancellationToken);
        return PrivateInvitationRules.ReadOwn(
            invitationActor,
            invitationActor.UserId ?? "",
            memberships,
            invitation);
    }

    public async Task<PrivateInvitationOutcome> ListOwnAsync(ActorContext? actor, CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = PrivateInvitationRules.AuthorizeContractorPm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var orgIds = PrivateInvitationRules.ActivePmOrgIds(actor.UserId, memberships);
        var invitations = await store.ListInvitationsForOrganisationsAsync(orgIds, cancellationToken);
        return PrivateInvitationRules.ListOwn(invitationActor, actor.UserId, memberships, invitations);
    }

    public async Task<PrivateInvitationOutcome> RespondAsync(
        ActorContext? actor,
        InvitationResponseInput input,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = PrivateInvitationRules.AuthorizeContractorPm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        if (!string.IsNullOrWhiteSpace(input.ClientSuppliedOrganisationId))
        {
            return PrivateInvitationRules.Respond(
                invitationActor,
                invitationActor.UserId ?? "",
                [],
                null,
                input,
                clock.UtcNow);
        }

        var invitation = string.IsNullOrWhiteSpace(input.InvitationId)
            ? null
            : await store.FindInvitationAsync(input.InvitationId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        var decided = PrivateInvitationRules.Respond(
            invitationActor,
            actor.UserId,
            memberships,
            invitation,
            input,
            clock.UtcNow);
        if (!decided.Succeeded || decided.Invitations is null)
        {
            return decided;
        }

        var committed = await store.CommitResponseAsync(
            decided.Invitations[0],
            InvitationStatuses.Invited,
            cancellationToken);
        if (!committed)
        {
            return PrivateInvitationOutcome.Fail(
                InvitationFailures.StaleResponse,
                "The invitation response was already recorded.");
        }

        return decided;
    }

    public async Task<PrivateInvitationOutcome> ReadSharedDocumentAsync(
        ActorContext? actor,
        string invitationId,
        string documentId,
        CancellationToken cancellationToken)
    {
        var invitationActor = ToActor(actor);
        var gate = PrivateInvitationRules.AuthorizeContractorPm(invitationActor);
        if (!gate.Succeeded)
        {
            return gate;
        }

        var invitation = await store.FindInvitationAsync(invitationId, cancellationToken);
        var document = await store.FindDocumentAsync(documentId, cancellationToken);
        var memberships = await store.ListMembershipsAsync(actor!.UserId, cancellationToken);
        return PrivateInvitationRules.ReadSharedDocument(
            invitationActor,
            actor.UserId,
            memberships,
            invitation,
            document);
    }

    private static InvitationActor ToActor(ActorContext? actor) =>
        actor is null
            ? new InvitationActor(null, null, false)
            : new InvitationActor(actor.UserId, MapCategory(actor.Role), true);

    private static string MapCategory(ActorRole role) => role switch
    {
        ActorRole.Owner => AccountCategories.ProjectOwner,
        ActorRole.ContractorPm => AccountCategories.ContractorPm,
        ActorRole.SiteSupervisor => AccountCategories.SiteSupervisor,
        ActorRole.PlatformAdmin => AccountCategories.PlatformAdmin,
        _ => "Unknown"
    };
}
