using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// M7-04 Admin project registry search/pagination and dashboard metadata aggregates.
/// Platform Admin + MFA only. Private commercial fields are never accepted or returned.
/// </summary>
public static class AdminProjectRegistryService
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    private static readonly HashSet<string> DeniedCommercialQueryFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "quote",
        "quotes",
        "privateQuote",
        "wage",
        "wages",
        "vault",
        "companyAiVault",
        "chat",
        "privateChat",
        "financialDetail",
        "contractSum",
        "contractValue",
        "bankSlip",
        "ownerEmail",
        "ownerPhone",
        "fullSiteAddress"
    };

    public static AdminGovernanceResult<AdminProjectRegistryPage> Search(
        ActorContext actor,
        IEnumerable<AdminProjectRegistryRecord> source,
        AdminProjectRegistryQuery query)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailPage(gate.Error!);

        if (query.Page < 1)
        {
            return AdminGovernanceResult<AdminProjectRegistryPage>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "page must be >= 1.");
        }

        if (query.PageSize < 1)
        {
            return AdminGovernanceResult<AdminProjectRegistryPage>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "pageSize must be >= 1.");
        }

        if (query.PageSize > MaxPageSize)
        {
            return AdminGovernanceResult<AdminProjectRegistryPage>.Fail(
                AdminGovernanceErrorCode.PageSizeExceeded,
                $"pageSize cannot exceed {MaxPageSize}.");
        }

        var filtered = source
            .Where(r => MatchesDistrict(r, query.District))
            .Where(r => MatchesLifecycle(r, query.LifecycleStatus))
            .Where(r => MatchesSearchText(r, query.SearchText))
            .OrderByDescending(r => r.CreatedAtUtc)
            .ThenBy(r => r.ProjectId)
            .ToList();

        var total = filtered.Count;
        var skip = (query.Page - 1) * query.PageSize;
        var items = filtered.Skip(skip).Take(query.PageSize).ToList();
        var hasMore = skip + items.Count < total;

        return AdminGovernanceResult<AdminProjectRegistryPage>.Ok(
            new AdminProjectRegistryPage(items, query.Page, query.PageSize, total, hasMore));
    }

    public static AdminGovernanceResult<AdminDashboardSnapshot> BuildDashboard(
        ActorContext actor,
        IEnumerable<AdminProjectRegistryRecord> portfolio,
        int totalNonAdminUsers,
        int pendingVerificationCases,
        string reportingPeriod)
    {
        var gate = EnsureAdminWithMfa(actor);
        if (!gate.IsSuccess)
            return FailDashboard(gate.Error!);

        if (totalNonAdminUsers < 0 || pendingVerificationCases < 0)
        {
            return AdminGovernanceResult<AdminDashboardSnapshot>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "Dashboard counters cannot be negative.");
        }

        if (string.IsNullOrWhiteSpace(reportingPeriod))
        {
            return AdminGovernanceResult<AdminDashboardSnapshot>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "reportingPeriod is required.");
        }

        var records = portfolio.ToList();
        var lifecycleCounts = records
            .GroupBy(r => r.LifecycleStatus.ToString())
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        return AdminGovernanceResult<AdminDashboardSnapshot>.Ok(
            new AdminDashboardSnapshot(
                totalNonAdminUsers,
                records.Count,
                pendingVerificationCases,
                reportingPeriod.Trim(),
                lifecycleCounts));
    }

    /// <summary>
    /// Rejects any attempt to query or enrich registry results with commercial/private fields.
    /// </summary>
    public static AdminGovernanceResult<object> DenyCommercialField(string fieldName)
    {
        if (string.IsNullOrWhiteSpace(fieldName))
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                "fieldName is required.");
        }

        if (!DeniedCommercialQueryFields.Contains(fieldName.Trim()))
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ValidationFailed,
                $"Field '{fieldName}' is not a known commercial denial token.");
        }

        return AdminGovernanceResult<object>.Fail(
            AdminGovernanceErrorCode.CommercialFieldDenied,
            $"Admin registry/dashboard denies commercial field '{fieldName}'. OPEN_POLICY BRD-O06.");
    }

    public static bool IsDeniedCommercialQueryField(string fieldName) =>
        !string.IsNullOrWhiteSpace(fieldName) &&
        DeniedCommercialQueryFields.Contains(fieldName.Trim());

    private static AdminGovernanceResult<object> EnsureAdminWithMfa(ActorContext actor)
    {
        if (actor.Role != ActorRole.PlatformAdmin)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.ActorNotInScope,
                $"Role {actor.Role} cannot access Admin project registry.");
        }

        if (!actor.MfaVerified)
        {
            return AdminGovernanceResult<object>.Fail(
                AdminGovernanceErrorCode.MfaRequired,
                "Platform Admin MFA is required for Admin project registry.");
        }

        return AdminGovernanceResult<object>.Ok(new object());
    }

    private static bool MatchesDistrict(AdminProjectRegistryRecord record, string? district) =>
        string.IsNullOrWhiteSpace(district) ||
        record.District.Equals(district.Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool MatchesLifecycle(
        AdminProjectRegistryRecord record,
        ProjectLifecycleStatus? lifecycleStatus) =>
        lifecycleStatus is null || record.LifecycleStatus == lifecycleStatus;

    private static bool MatchesSearchText(AdminProjectRegistryRecord record, string? searchText)
    {
        if (string.IsNullOrWhiteSpace(searchText))
            return true;

        var needle = searchText.Trim();
        return record.District.Contains(needle, StringComparison.OrdinalIgnoreCase)
            || record.LifecycleStatus.ToString().Contains(needle, StringComparison.OrdinalIgnoreCase)
            || record.ProjectId.ToString().Contains(needle, StringComparison.OrdinalIgnoreCase);
    }

    private static AdminGovernanceResult<AdminProjectRegistryPage> FailPage(AdminGovernanceError error) =>
        AdminGovernanceResult<AdminProjectRegistryPage>.Fail(error.Code, error.Message);

    private static AdminGovernanceResult<AdminDashboardSnapshot> FailDashboard(AdminGovernanceError error) =>
        AdminGovernanceResult<AdminDashboardSnapshot>.Fail(error.Code, error.Message);
}
