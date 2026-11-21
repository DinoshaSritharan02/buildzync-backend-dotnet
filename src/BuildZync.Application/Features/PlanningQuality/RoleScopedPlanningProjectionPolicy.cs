using System.Reflection;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Features.PlanningQuality;

/// <summary>
/// M4-04 role-scoped planning/progress projections.
/// PM may see firm-private wages/rates/costs; Supervisor/Owner/Admin payloads must not.
/// </summary>
public sealed class RoleScopedPlanningProjectionPolicy
{
    private static readonly HashSet<string> PrivateCommercialFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "wage",
        "wages",
        "WageTotalMinorUnits",
        "InternalLabourRateMinorUnits",
        "labourRate",
        "rate",
        "rates",
        "InternalCostMinorUnits",
        "cost",
        "costs",
        "MarginMinorUnits",
        "margin",
        "unitPrice",
        "supplierPrice"
    };

    public bool IsPrivateCommercialField(string fieldName) =>
        PrivateCommercialFields.Contains(fieldName);

    public PmTaskPlanningDto ProjectForPm(ActorContext actor, TaskPlanningSource source)
    {
        EnsureRole(actor, ActorRole.ContractorPm);
        EnsureAssigned(actor, source.ProjectId);

        return new PmTaskPlanningDto(
            source.TaskId,
            source.ProjectId,
            source.MilestoneId,
            source.TaskCode,
            source.Title,
            source.Status,
            source.CompletionPct,
            source.PublishedToOwner,
            source.AssignedToUserId,
            source.InternalLabourRateMinorUnits,
            source.InternalCostMinorUnits,
            source.WageTotalMinorUnits);
    }

    public SupervisorTaskPlanningDto ProjectForSupervisor(ActorContext actor, TaskPlanningSource source)
    {
        EnsureRole(actor, ActorRole.SiteSupervisor);
        EnsureAssigned(actor, source.ProjectId);

        return new SupervisorTaskPlanningDto(
            source.TaskId,
            source.ProjectId,
            source.MilestoneId,
            source.TaskCode,
            source.Title,
            source.Status,
            source.CompletionPct,
            source.AssignedToUserId);
    }

    public OwnerTaskPlanningDto? ProjectForOwner(ActorContext actor, TaskPlanningSource source)
    {
        EnsureRole(actor, ActorRole.ProjectOwner);
        EnsureAssigned(actor, source.ProjectId);

        if (!source.PublishedToOwner)
            return null;

        return new OwnerTaskPlanningDto(
            source.TaskId,
            source.ProjectId,
            source.MilestoneId,
            source.Title,
            source.Status,
            source.CompletionPct);
    }

    public AdminTaskPlanningMetadataDto ProjectForAdmin(
        ActorContext actor,
        Guid projectId,
        string lifecycleStatus,
        IReadOnlyList<TaskPlanningSource> sources)
    {
        if (!actor.IsPlatformAdminWithMfa)
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for Admin planning metadata.");
        }

        return new AdminTaskPlanningMetadataDto(
            projectId,
            sources.Count,
            sources.Count(s => s.PublishedToOwner),
            lifecycleStatus);
    }

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type projectionDtoType)
    {
        var leaks = new List<string>();

        foreach (var property in projectionDtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (IsPrivateCommercialField(property.Name) ||
                PrivateCommercialFields.Any(f =>
                    property.Name.Contains(f, StringComparison.OrdinalIgnoreCase)))
            {
                // Avoid false positives on benign names like "ProjectId" containing nothing commercial.
                if (LooksLikeCommercialProperty(property.Name))
                    leaks.Add(property.Name);
            }
        }

        return leaks;
    }

    private static bool LooksLikeCommercialProperty(string name) =>
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Rate", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cost", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Margin", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Price", StringComparison.OrdinalIgnoreCase);

    private static void EnsureRole(ActorContext actor, ActorRole expected)
    {
        if (actor.Role != expected)
        {
            throw new UnauthorizedAccessException(
                $"Actor role {actor.Role} cannot use {expected} planning projection.");
        }
    }

    private static void EnsureAssigned(ActorContext actor, Guid projectId)
    {
        if (!actor.IsAssignedTo(projectId))
        {
            throw new UnauthorizedAccessException(
                $"Actor '{actor.UserId}' is not assigned to project '{projectId}'.");
        }
    }
}
