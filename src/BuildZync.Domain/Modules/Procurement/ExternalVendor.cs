namespace BuildZync.Domain.Modules.Procurement;

public class ExternalVendor
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string VendorName { get; set; }

    public required string ContactPerson { get; set; }

    public required string Phone { get; set; }

    public string? Email { get; set; }

    public required string Address { get; set; }

    public string? TaxRegNo { get; set; }

    public required string Category { get; set; }

    public decimal Rating { get; set; } = 4.50m;

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }
}
