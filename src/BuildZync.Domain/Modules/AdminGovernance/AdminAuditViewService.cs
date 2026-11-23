using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// M7-05 immutable Admin audit history views. Append-only; prior events never mutate.
/// </summary>
public static class AdminAuditViewService
{
    public static AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>> ListImmutableHistory(
        ActorContext actor,
        IEnumerable<AdminAuditEvent> source,
        Guid? subjectId = null,
        AdminAuditCategory? category = null)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
        {
            return AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>>.Fail(
                gate.Error!.Code,
                gate.Error.Message);
        }

        var items = source
            .Where(e => subjectId is null || e.SubjectId == subjectId)
            .Where(e => category is null || e.Category == category)
            .OrderBy(e => e.OccurredAt)
            .ThenBy(e => e.Id)
            .ToList();

        return AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>>.Ok(items);
    }

    /// <summary>Rejects any attempt to rewrite an existing audit row.</summary>
    public static AdminGovernanceResult<object> RejectMutation(
        AdminAuditEvent existing,
        AdminAuditEvent proposedRewrite)
    {
        if (existing.Id != proposedRewrite.Id)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "Rewrite must target the same audit event id.");
        }

        return AdminGovernanceResult<object>.Fail(
            AdminGovernanceErrorCode.AuditImmutable,
            $"Audit event '{existing.Id}' is immutable; history must be preserved.");
    }

    public static AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>> Append(
        ActorContext actor,
        IReadOnlyList<AdminAuditEvent> history,
        AdminAuditEvent nextEvent)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
        {
            return AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>>.Fail(
                gate.Error!.Code,
                gate.Error.Message);
        }

        if (history.Any(e => e.Id == nextEvent.Id))
        {
            return AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                $"Audit event '{nextEvent.Id}' already exists; duplicates are not appended.");
        }

        var next = history.ToList();
        next.Add(nextEvent);
        return AdminGovernanceResult<IReadOnlyList<AdminAuditEvent>>.Ok(next);
    }

    private static AdminGovernanceResult<object> EnsureAdminWithMfa(ActorContext actor)
    {
        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot view Admin audit history.");
        }

        if (!actor.MfaVerified)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.MfaRequired,
                "Platform Admin MFA is required for audit views.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }
}
