using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Documents;

/// <summary>M6-05 actor scope for documents/drawings.</summary>
public static class DocumentActorScopePolicy
{
    public static DocumentsResult<ActorContext> EnsureAssignedPm(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm)
        {
            return DocumentsResult<ActorContext>.Fail(
                DocumentsErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot register or publish project documents.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return DocumentsResult<ActorContext>.Fail(
                DocumentsErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return DocumentsResult<ActorContext>.Ok(actor);
    }

    public static DocumentsResult<ActorContext> EnsureAssignedOwner(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            return DocumentsResult<ActorContext>.Fail(
                DocumentsErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot acknowledge Owner documents.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return DocumentsResult<ActorContext>.Fail(
                DocumentsErrorCode.ActorNotInScope,
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return DocumentsResult<ActorContext>.Ok(actor);
    }

    public static DocumentsResult<ActorContext> EnsureAssignedSupervisor(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.SiteSupervisor)
        {
            return DocumentsResult<ActorContext>.Fail(
                DocumentsErrorCode.ActorNotInScope,
                $"Role {actor.Role} is not SiteSupervisor.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return DocumentsResult<ActorContext>.Fail(
                DocumentsErrorCode.ActorNotInScope,
                $"Supervisor '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return DocumentsResult<ActorContext>.Ok(actor);
    }
}
