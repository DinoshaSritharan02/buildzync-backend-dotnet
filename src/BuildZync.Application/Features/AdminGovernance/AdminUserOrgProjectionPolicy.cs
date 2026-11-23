using System.Reflection;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Features.AdminGovernance;

/// <summary>M7-03 Admin user/org directory projections — metadata only.</summary>
public sealed class AdminUserOrgProjectionPolicy
{
    public AdminUserDirectoryItemDto ProjectUser(ActorContext actor, PlatformUserAccount account)
    {
        EnsureAdminWithMfa(actor);

        return new AdminUserDirectoryItemDto(
            account.UserId,
            account.PlatformRole.ToString(),
            account.AccountStatus.ToString(),
            account.OrganisationId,
            account.CompanyVerificationStatus?.ToString(),
            account.RowVersion,
            account.SuspendedAt,
            account.SuspensionReason);
    }

    public AdminOrganisationDirectoryItemDto ProjectOrganisation(
        ActorContext actor,
        PlatformOrganisationAccount organisation)
    {
        EnsureAdminWithMfa(actor);

        return new AdminOrganisationDirectoryItemDto(
            organisation.OrganisationId,
            organisation.DisplayName,
            organisation.AccountStatus.ToString(),
            organisation.VerificationStatus.ToString(),
            organisation.RowVersion,
            organisation.SuspendedAt,
            organisation.SuspensionReason);
    }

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
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Chat", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Contract", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("BankSlip", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Financial", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("OwnerEmail", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("OwnerPhone", StringComparison.OrdinalIgnoreCase);

    private static void EnsureAdminWithMfa(ActorContext actor)
    {
        if (!actor.IsPlatformAdminWithMfa)
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for user/org directory projections.");
        }
    }
}
