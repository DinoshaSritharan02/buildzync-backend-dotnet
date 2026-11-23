using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>
/// Bounded Admin registry search (M7-04). Filters are metadata-only;
/// commercial fields (quotes, wages, vault, chat, finance) are not queryable.
/// </summary>
public sealed record AdminProjectRegistryQuery(
    string? District = null,
    ProjectLifecycleStatus? LifecycleStatus = null,
    string? SearchText = null,
    int Page = 1,
    int PageSize = AdminProjectRegistryService.DefaultPageSize);
