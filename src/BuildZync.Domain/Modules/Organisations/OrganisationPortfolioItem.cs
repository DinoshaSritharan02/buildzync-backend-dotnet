namespace BuildZync.Domain.Modules.Organisations;

public class OrganisationPortfolioItem
{
    public required string Id { get; set; }

    public required string OrgId { get; set; }

    public required string Title { get; set; }

    public required string Category { get; set; }

    public required string CompletionYear { get; set; }

    public required string SizeDescription { get; set; }

    public required string ImageUrl { get; set; }

    public string? Description { get; set; }
}
