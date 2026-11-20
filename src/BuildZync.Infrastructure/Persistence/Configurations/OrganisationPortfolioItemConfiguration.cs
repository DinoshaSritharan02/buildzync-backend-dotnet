using BuildZync.Domain.Modules.Organisations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class OrganisationPortfolioItemConfiguration : IEntityTypeConfiguration<OrganisationPortfolioItem>
{
    public void Configure(EntityTypeBuilder<OrganisationPortfolioItem> builder)
    {
        builder.ToTable("organisation_portfolio_items");
        builder.HasKey(item => item.Id);

        builder.Property(item => item.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(item => item.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.Property(item => item.Title).HasColumnName("title").HasMaxLength(180).IsRequired();
        builder.Property(item => item.Category).HasColumnName("category").HasMaxLength(80).IsRequired();
        builder.Property(item => item.CompletionYear).HasColumnName("completion_year").HasMaxLength(8).IsRequired();
        builder.Property(item => item.SizeDescription).HasColumnName("size_description").HasMaxLength(64).IsRequired();
        builder.Property(item => item.ImageUrl).HasColumnName("image_url").HasColumnType("text").IsRequired();
        builder.Property(item => item.Description).HasColumnName("description").HasColumnType("text");

        builder.HasOne<Organisation>()
            .WithMany()
            .HasForeignKey(item => item.OrgId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
