using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.FieldOperations;

/// <summary>
/// M5-01 actor scope: only assigned Site Supervisor may write daily logs / attendance.
/// Workers have no login and cannot self-service.
/// </summary>
public static class FieldActorScopePolicy
{
    public static FieldOperationsResult<ActorContext> EnsureAssignedSupervisor(
        ActorContext actor,
        Guid projectId)
    {
        if (actor.Role != ActorRole.SiteSupervisor)
        {
            return FieldOperationsResult<ActorContext>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot author field daily logs or attendance.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return FieldOperationsResult<ActorContext>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                $"Supervisor '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return FieldOperationsResult<ActorContext>.Ok(actor);
    }

    /// <summary>Explicit denial path — workers never authenticate as BuildZync users.</summary>
    public static FieldOperationsResult<object> RejectWorkerSelfService(Guid? attemptedWorkerUserId = null) =>
        FieldOperationsResult<object>.Fail(
            FieldOperationsErrorCode.WorkerSelfServiceDenied,
            attemptedWorkerUserId is Guid id
                ? $"Worker self-service denied for user '{id}'. Workforce members have no BuildZync login."
                : "Worker self-service denied. Workforce members have no BuildZync login.");

    /// <summary>M5-03 — Contractor PM must be project-scoped for review/publish.</summary>
    public static FieldOperationsResult<ActorContext> EnsureAssignedPm(
        ActorContext actor,
        Guid projectId)
    {
        if (actor.Role != ActorRole.ContractorPm)
        {
            return FieldOperationsResult<ActorContext>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot PM-review or publish daily reports.");
        }

        if (!actor.IsAssignedTo(projectId))
        {
            return FieldOperationsResult<ActorContext>.Fail(
                FieldOperationsErrorCode.ActorNotInScope,
                $"PM '{actor.UserId}' is not assigned to project '{projectId}'.");
        }

        return FieldOperationsResult<ActorContext>.Ok(actor);
    }
}
