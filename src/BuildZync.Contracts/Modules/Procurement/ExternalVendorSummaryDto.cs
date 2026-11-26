namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>External vendor directory row — no login / UserId surface.</summary>
public sealed record ExternalVendorSummaryDto(
    Guid VendorId,
    Guid OrganisationId,
    string VendorName,
    string Category,
    bool IsActive);
