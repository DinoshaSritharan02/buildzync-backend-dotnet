using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;

namespace BuildZync.Application.Features.OwnerDrafts;

public interface IOwnerDraftStore
{
    Task<Project?> FindAsync(string projectId, CancellationToken cancellationToken);

    Task<IReadOnlyList<Project>> ListByOwnerAsync(string ownerUserId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Project>>([]);

    /// <summary>
    /// Inserts the project when its id is absent. A false result means the id was not inserted.
    /// Callers must not load or return the existing row.
    /// </summary>
    Task<bool> InsertIfAbsentAsync(Project project, CancellationToken cancellationToken);

    Task UpdateAsync(Project project, long originalRowVersion, CancellationToken cancellationToken);

    Task<bool> IsLockedByActiveTenderOrAgreementAsync(string projectId, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

public sealed class OwnerDraftConcurrencyConflictException : Exception
{
    public OwnerDraftConcurrencyConflictException()
        : base("The stored row version changed before the draft update was saved.")
    {
    }
}

public sealed class OwnerDraftApplicationService(IOwnerDraftStore store, IDraftIdGenerator ids)
{
    public async Task<DraftOutcome> CreateAsync(
        ActorContext? actor,
        DraftCreateInput input,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var created = OwnerDraftRules.Create(ToActor(actor), input, ids, now);
        if (!created.Succeeded || created.Project is null)
        {
            return created;
        }

        var inserted = await store.InsertIfAbsentAsync(created.Project, cancellationToken);
        if (!inserted)
        {
            return DraftOutcome.Fail(
                DraftFailures.IdConflict,
                "The draft could not be stored.");
        }

        return created;
    }

    public async Task<DraftOutcome> ReadAsync(
        ActorContext? actor,
        string projectId,
        CancellationToken cancellationToken)
    {
        var access = OwnerDraftRules.Read(ToActor(actor), project: null);
        if (!access.Succeeded && access.Failure != DraftFailures.NotFound)
        {
            return access;
        }

        var project = await store.FindAsync(projectId, cancellationToken);
        return OwnerDraftRules.Read(ToActor(actor), project);
    }

    public async Task<(DraftOutcome Gate, IReadOnlyList<Project> Projects)> ListForOwnerAsync(
        ActorContext? actor,
        CancellationToken cancellationToken)
    {
        var draftActor = ToActor(actor);
        if (!draftActor.IsAuthenticated || string.IsNullOrWhiteSpace(draftActor.UserId))
        {
            return (DraftOutcome.Fail(DraftFailures.Unauthenticated, "Authentication is required."), []);
        }

        if (!string.Equals(draftActor.AccountCategory, AccountCategories.ProjectOwner, StringComparison.Ordinal))
        {
            return (DraftOutcome.Fail(DraftFailures.WrongRole, "This action is limited to the project owner."), []);
        }

        var projects = await store.ListByOwnerAsync(draftActor.UserId, cancellationToken);
        return (DraftOutcome.Ok(new Project
        {
            Id = "list",
            Title = "list",
            ProjectCode = "list",
            ProjectType = "list",
            Location = "list",
            District = "list",
            Status = OwnerDraftRules.StoredDraftStatus,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        }), projects);
    }

    public async Task<DraftOutcome> EditAsync(
        ActorContext? actor,
        string projectId,
        DraftEditInput input,
        long expectedRowVersion,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var actorGate = OwnerDraftRules.Read(ToActor(actor), project: null);
        if (!actorGate.Succeeded && actorGate.Failure != DraftFailures.NotFound)
        {
            return actorGate;
        }

        var project = await store.FindAsync(projectId, cancellationToken);
        if (project is null)
        {
            return DraftOutcome.Fail(DraftFailures.NotFound, "The draft is not available.");
        }

        if (await store.IsLockedByActiveTenderOrAgreementAsync(projectId, cancellationToken))
        {
            return DraftOutcome.Fail(
                DraftFailures.NotDraft,
                "Project details are locked while an active tender round or agreement is in progress.");
        }

        var edited = OwnerDraftRules.Edit(ToActor(actor), project, input, expectedRowVersion, now);
        if (!edited.Succeeded || edited.Project is null)
        {
            return edited;
        }

        try
        {
            await store.UpdateAsync(edited.Project, expectedRowVersion, cancellationToken);
        }
        catch (OwnerDraftConcurrencyConflictException)
        {
            return DraftOutcome.Fail(
                DraftFailures.StaleVersion,
                "The stored row version changed before the draft update was saved.");
        }

        return edited;
    }

    public DraftOutcome InspectScopeDocument(ActorContext? actor, Project project, ProjectAttachment attachment) =>
        OwnerDraftRules.InspectScopeDocument(ToActor(actor), project, attachment);

    private static DraftActor ToActor(ActorContext? actor) =>
        actor is null
            ? new DraftActor(null, null, false)
            : new DraftActor(actor.UserId, MapCategory(actor.Role), true);

    private static string MapCategory(ActorRole role) => role switch
    {
        ActorRole.Owner => AccountCategories.ProjectOwner,
        ActorRole.ContractorPm => AccountCategories.ContractorPm,
        ActorRole.SiteSupervisor => AccountCategories.SiteSupervisor,
        ActorRole.PlatformAdmin => AccountCategories.PlatformAdmin,
        _ => "Unknown"
    };
}
