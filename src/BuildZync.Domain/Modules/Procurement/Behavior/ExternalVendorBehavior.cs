namespace BuildZync.Domain.Modules.Procurement;

/// <summary>
/// In-memory Dev2 supplier-directory contract. No login user id.
/// Canonical persistence remains <see cref="ExternalVendor"/>.
/// </summary>
public sealed record ExternalVendorBehavior(
    Guid Id,
    Guid OrganisationId,
    string VendorName,
    string ContactPerson,
    string Phone,
    string Category,
    bool IsActive,
    string? Email = null);
