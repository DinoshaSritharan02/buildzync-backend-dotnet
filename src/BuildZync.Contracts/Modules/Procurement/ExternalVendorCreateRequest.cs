namespace BuildZync.Contracts.Modules.Procurement;

/// <summary>PM registers an external vendor directory record (no login / UserId).</summary>
public sealed record ExternalVendorCreateRequest(
    string VendorName,
    string Category,
    string ContactPerson,
    string Phone,
    string? Email = null);
