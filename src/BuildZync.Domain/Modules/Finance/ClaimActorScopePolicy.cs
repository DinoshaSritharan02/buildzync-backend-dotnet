using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Finance;

/// <summary>M6-08 actor scope for claims (PM drafts/submits; Owner decides).</summary>
public static class ClaimActorScopePolicy
{
    public static FinanceResult<ActorContext> EnsureAssignedPm(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm)
        {
            return FinanceResult<ActorContext>.Fail(
                FinanceErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot draft or submit claims.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return FinanceResult<ActorContext>.Fail(
                FinanceErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return FinanceResult<ActorContext>.Ok(actor);
    }

    public static FinanceResult<ActorContext> EnsureAssignedOwner(ActorContext actor, Guid projectId)
    {
        if (actor.Role != ActorRole.ProjectOwner)
        {
            return FinanceResult<ActorContext>.Fail(
                FinanceErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot approve or reject claims.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return FinanceResult<ActorContext>.Fail(
                FinanceErrorCode.ActorNotInScope,
                $"Owner '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return FinanceResult<ActorContext>.Ok(actor);
    }
}
