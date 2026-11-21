using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.HandoverReviews;

/// <summary>M8-01 actor scope for handover package assembly / Owner review.</summary>
public static class HandoverActorScopePolicy
{
    public static HandoverResult<ActorContext> EnsureAssignedPm(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm)
        {
            return HandoverResult<ActorContext>.Fail(
                HandoverErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot assemble or publish handover packages.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return HandoverResult<ActorContext>.Fail(
                HandoverErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return HandoverResult<ActorContext>.Ok(actor);
    }

    public static HandoverResult<ActorContext> EnsureAssignedOwner(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            return HandoverResult<ActorContext>.Fail(
                HandoverErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot return or acknowledge handover packages.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return HandoverResult<ActorContext>.Fail(
                HandoverErrorCode.ActorNotInScope,
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return HandoverResult<ActorContext>.Ok(actor);
    }
}
