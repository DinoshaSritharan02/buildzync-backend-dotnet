namespace BuildZync.Contracts.Modules.AdminGovernance;

/// <summary>
/// Bounded Admin project registry page (M7-04). Items are metadata-only;
/// private quotes, wages, Vault, chat and financial detail are excluded.
/// </summary>
public sealed record AdminProjectRegistryPageDto(
    IReadOnlyList<AdminProjectRegistryItemDto> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool HasMore);
