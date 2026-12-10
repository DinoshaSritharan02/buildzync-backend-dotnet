using System.Reflection;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.AdminGovernance;

namespace BuildZync.Application.Features.AdminGovernance;

/// <summary>
/// Enforces metadata-only Admin projections for M0-09 / M7-04.
/// Commercial and private operational fields are denied by default (BRD-O06 OPEN_POLICY).
/// </summary>
public sealed class AdminMetadataProjectionPolicy
{
    private static readonly HashSet<string> ForbiddenCommercialFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "contractSum",
        "contractValue",
        "revisedContractValue",
        "financialProgress",
        "financialDetail",
        "bankSlip",
        "wage",
        "wages",
        "margin",
        "quote",
        "quotes",
        "privateQuote",
        "companyAiVault",
        "vault",
        "ownerContact",
        "ownerPhone",
        "ownerEmail",
        "fullSiteAddress",
        "privateChat",
        "chat",
        "unpublishedEvidence"
    };

    public bool CanAccessGovernance(ActorContext actor) =>
        actor.IsPlatformAdminWithMfa;

    public bool IsForbiddenCommercialField(string fieldName) =>
        ForbiddenCommercialFields.Contains(fieldName);

    public AdminDashboardMetadataDto CreateSafeDashboard(
        ActorContext actor,
        int totalNonAdminUsers,
        int projectPortfolioCount,
        int pendingVerificationCases,
        string reportingPeriod)
    {
        if (!CanAccessGovernance(actor))
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for governance dashboard access.");
        }

        return new AdminDashboardMetadataDto(
            totalNonAdminUsers,
            projectPortfolioCount,
            pendingVerificationCases,
            reportingPeriod);
    }

    public AdminDashboardMetadataDto ProjectDashboard(
        ActorContext actor,
        AdminDashboardSnapshot snapshot)
    {
        if (!CanAccessGovernance(actor))
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for governance dashboard access.");
        }

        return new AdminDashboardMetadataDto(
            snapshot.TotalNonAdminUsers,
            snapshot.ProjectPortfolioCount,
            snapshot.PendingVerificationCases,
            snapshot.ReportingPeriod);
    }

    public AdminProjectRegistryItemDto CreateSafeRegistryItem(
        ActorContext actor,
        Guid projectId,
        string lifecycleStatus,
        string district,
        DateTimeOffset createdAtUtc)
    {
        if (!CanAccessGovernance(actor))
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for project registry access.");
        }

        return new AdminProjectRegistryItemDto(
            projectId,
            lifecycleStatus,
            district,
            createdAtUtc);
    }

    public AdminProjectRegistryItemDto ProjectRegistryItem(
        ActorContext actor,
        AdminProjectRegistryRecord record)
    {
        if (!CanAccessGovernance(actor))
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for project registry access.");
        }

        return new AdminProjectRegistryItemDto(
            record.ProjectId,
            record.LifecycleStatus.ToString(),
            record.District,
            record.CreatedAtUtc);
    }

    public AdminProjectRegistryPageDto ProjectRegistryPage(
        ActorContext actor,
        AdminProjectRegistryPage page)
    {
        if (!CanAccessGovernance(actor))
        {
            throw new UnauthorizedAccessException(
                "Platform Admin MFA context is required for project registry access.");
        }

        var items = page.Items
            .Select(r => new AdminProjectRegistryItemDto(
                r.ProjectId,
                r.LifecycleStatus.ToString(),
                r.District,
                r.CreatedAtUtc))
            .ToList();

        return new AdminProjectRegistryPageDto(
            items,
            page.Page,
            page.PageSize,
            page.TotalCount,
            page.HasMore);
    }

    public IReadOnlyList<string> DetectPrivateFieldLeakage(Type projectionDtoType)
    {
        var leaks = new List<string>();

        foreach (var property in projectionDtoType.GetProperties(BindingFlags.Instance | BindingFlags.Public))
        {
            if (LooksLikePrivateOrCommercial(property.Name))
                leaks.Add(property.Name);
        }

        return leaks;
    }

    private static bool LooksLikePrivateOrCommercial(string name) =>
        name.Contains("Wage", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Quote", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Vault", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Chat", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Contract", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Financial", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("BankSlip", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("OwnerEmail", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("OwnerPhone", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("FullSiteAddress", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Margin", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Cost", StringComparison.OrdinalIgnoreCase) ||
        name.Contains("Rate", StringComparison.OrdinalIgnoreCase);
}
