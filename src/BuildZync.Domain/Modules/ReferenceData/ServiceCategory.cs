namespace BuildZync.Domain.Modules.ReferenceData;

public class ServiceCategory
{
    public required string Id { get; set; }

    public required string Code { get; set; }

    public required string NameEn { get; set; }

    public required string NameTa { get; set; }

    public required string NameSi { get; set; }

    public required string IconName { get; set; }

    public bool IsActive { get; set; } = true;

    public int DisplayOrder { get; set; }
}
