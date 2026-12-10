using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.DecisionsVariations;

/// <summary>M6-12 actor scope for variations.</summary>
public static class VariationActorScopePolicy
{
    public static DecisionsVariationsResult<ActorContext> EnsureAssignedPm(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm)
        {
            return DecisionsVariationsResult<ActorContext>.Fail(
                DecisionsVariationsErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot draft/propose/apply variations.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return DecisionsVariationsResult<ActorContext>.Fail(
                DecisionsVariationsErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return DecisionsVariationsResult<ActorContext>.Ok(actor);
    }

    public static DecisionsVariationsResult<ActorContext> EnsureAssignedOwner(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            return DecisionsVariationsResult<ActorContext>.Fail(
                DecisionsVariationsErrorCode.UnauthorizedApproval,
                $"Role {actor.Role} cannot approve or reject Owner variation decisions.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return DecisionsVariationsResult<ActorContext>.Fail(
                DecisionsVariationsErrorCode.UnauthorizedApproval,
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return DecisionsVariationsResult<ActorContext>.Ok(actor);
    }
}
