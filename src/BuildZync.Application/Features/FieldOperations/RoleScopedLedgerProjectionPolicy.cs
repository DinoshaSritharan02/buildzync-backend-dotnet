using System.Reflection;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.Features.FieldOperations;

/// <summary>
/// M6-04 role-scoped workforce/machinery day-ledger projections.
/// PM may see firm-private wages/rates; Supervisor/Owner/Admin payloads must not.
/// </summary>
public sealed class RoleScopedLedgerProjectionPolicy
{
    private static readonly HashSet<string> PrivateCommercialFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "wage",
        "wages",
        "DailyWageMinorUnits",
        "AccruedWageMinorUnits",
        "LabourAccrualMinorUnits",
        "MachineryAccrualMinorUnits",
        "GrandTotalMinorUnits",
        "DailyRateMinorUnits",
        "AccruedHireMinorUnits",
        "rate",
        "rates",
        "cost",
        "costs",
        "margin"
    };

    public bool IsPrivateCommercialField(string fieldName) =>
        PrivateCommercialFields.Contains(fieldName);

    public PmDayLedgerDto ProjectForPm(ActorContext actor, ProjectDayLedger ledger)
    {
        EnsureRole(actor, ActorRole.ContractorPm);
        EnsureAssigned(actor, ledger.ProjectId);

        return new PmDayLedgerDto(
            ledger.ProjectId,
            ledger.OrganisationId,
            ledger.LedgerDate,
            ledger.PresentHeadcount,
            ledger.TotalHoursWorked,
            ledger.LabourAccrualMinorUnits,
            ledger.MachineryAccrualMinorUnits,
            ledger.GrandTotalMinorUnits,
            ledger.WorkforceLines.Select(l => new PmWorkforceLedgerLineDto(
                l.WorkforceMemberId,
                l.FullName,
                l.TradeType,
                l.HoursWorked,
                l.IsPresent,
                l.DailyWageMinorUnits,
                l.AccruedWageMinorUnits)).ToList(),
            ledger.MachineryLines.Select(l => new PmMachineryLedgerLineDto(
                l.MachineryRentalId,
                l.EquipmentType,
                l.BillableDays,
                l.DailyRateMinorUnits,
                l.AccruedHireMinorUnits)).ToList());
    }

    public SupervisorDayLedgerDto ProjectForSupervisor(ActorContext actor, ProjectDayLedger ledger)
    {
        EnsureRole(actor, ActorRole.SiteSupervisor);
        EnsureAssigned(actor, ledger.ProjectId);

        return new SupervisorDayLedgerDto(
            ledger.ProjectId,
            ledger.LedgerDate,
            ledger.PresentHeadcount,
            ledger.TotalHoursWorked,
            ledger.WorkforceLines.Select(l => new SupervisorWorkforceLedgerLineDto(
                l.WorkforceMemberId,
                l.FullName,
                l.TradeType,
                l.HoursWorked,
                l.IsPresent)).ToList(),
            ledger.MachineryLines.Select(l => new SupervisorMachineryLedgerLineDto(
                l.MachineryRentalId,
                l.EquipmentType,
                l.BillableDays)).ToList());
    }

    public OwnerDayLedgerSummaryDto? ProjectForOwner(
        ActorContext actor,
        ProjectDayLedger ledger,
        bool publishedToOwner,
        DateTimeOffset? publishedAt)
    {
        EnsureRole(actor, ActorRole.ProjectOwner);
        EnsureAssigned(actor, ledger.ProjectId);

        if (!publishedToOwner || publishedAt is null)
            return null;

        return new OwnerDayLedgerSummaryDto(
            ledger.ProjectId,
            ledger.LedgerDate,
            ledger.PresentHeadcount,
            ledger.TotalHoursWorked,
            publishedAt.Value);
    }

    public AdminDayLedgerMetadataDto ProjectForAdmin(ActorContext actor, ProjectDayLedger ledger)
    {
        if (!actor.IsPlatformAdminWithMfa)
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for Admin ledger metadata.");
        }

        return new AdminDayLedgerMetadataDto(
            ledger.ProjectId,
            ledger.LedgerDate,
            ledger.WorkforceLines.Count,
            ledger.PresentHeadcount,
            ledger.MachineryLines.Count);
    }

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type projectionDtoType)
    {
        var leaks = new List<string>();

        foreach (var property in projectionDtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksLikeCommercialProperty(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksLikeCommercialProperty(string name) =>
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Rate", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cost", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Margin", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Accrual", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Hire", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("GrandTotal", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Price", StringComparison.OrdinalIgnoreCase);

    private static void EnsureRole(ActorContext actor, ActorRole expected)
    {
        if (actor.Role != expected)
        {
            throw new UnauthorizedAccessException(
                $"Actor role {actor.Role} cannot use {expected} ledger projection.");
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
