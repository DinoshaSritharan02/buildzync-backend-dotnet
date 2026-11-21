using System.Reflection;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Features.AdminGovernance;

/// <summary>
/// M7-05 Admin announcement / audit projections. Metadata-only; no commercial leakage.
/// </summary>
public sealed class AdminAnnouncementProjectionPolicy
{
    public AdminAnnouncementSummaryDto ProjectSummary(ActorContext actor, PlatformAnnouncement announcement)
    {
        EnsureAdminWithMfa(actor);

        return new AdminAnnouncementSummaryDto(
            announcement.Id,
            announcement.Title,
            announcement.Audience.ToString(),
            announcement.Status.ToString(),
            announcement.PayloadVersion,
            announcement.IsPayloadImmutable,
            announcement.CreatedAt,
            announcement.PublishedAt);
    }

    public AdminAnnouncementAuditViewDto ProjectAuditView(ActorContext actor, AdminAuditEvent auditEvent)
    {
        EnsureAdminWithMfa(actor);

        return new AdminAnnouncementAuditViewDto(
            auditEvent.Id,
            auditEvent.Category.ToString(),
            auditEvent.Action,
            auditEvent.ActorUserId,
            auditEvent.SubjectId,
            auditEvent.SubjectVersion,
            auditEvent.Summary,
            auditEvent.OccurredAt);
    }

    public IReadOnlyList<AdminAnnouncementAuditViewDto> ProjectAuditHistory(
        ActorContext actor,
        IEnumerable<AdminAuditEvent> events) =>
        events.Select(e => ProjectAuditView(actor, e)).ToList();

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type dtoType)
    {
        var leaks = new List<string>();
        foreach (var property in dtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksPrivate(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksPrivate(string name) =>
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Quote", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Chat", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Contract", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("BankSlip", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Financial", StringComparison.OrdinalIgnoreCase);

    private static void EnsureAdminWithMfa(ActorContext actor)
    {
        if (!actor.IsPlatformAdminWithMfa)
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for announcement projections.");
        }
    }
}
