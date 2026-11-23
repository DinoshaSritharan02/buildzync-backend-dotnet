namespace BuildZync.Domain.Modules.AdminGovernance;

/// <summary>Paged metadata-only Admin project registry result.</summary>
public sealed record AdminProjectRegistryPage(
    IReadOnlyList<AdminProjectRegistryRecord> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasMore);
