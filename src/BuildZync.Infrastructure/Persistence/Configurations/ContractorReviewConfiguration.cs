using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ContractorReviewConfiguration : IEntityTypeConfiguration<ContractorReview>
{
    public void Configure(EntityTypeBuilder<ContractorReview> builder)
    {
        builder.ToTable("contractor_reviews", table =>
        {
            table.HasCheckConstraint("ck_contractor_reviews_rating_overall", "rating_overall IS NULL OR (rating_overall BETWEEN 1 AND 5)");
            table.HasCheckConstraint("ck_contractor_reviews_rating_punctuality", "rating_punctuality IS NULL OR (rating_punctuality BETWEEN 1 AND 5)");
            table.HasCheckConstraint("ck_contractor_reviews_rating_quality", "rating_quality IS NULL OR (rating_quality BETWEEN 1 AND 5)");
            table.HasCheckConstraint("ck_contractor_reviews_rating_budget", "rating_budget IS NULL OR (rating_budget BETWEEN 1 AND 5)");
        });

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.OwnerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RatingOverall).HasColumnName("rating_overall");
        builder.Property(row => row.RatingPunctuality).HasColumnName("rating_punctuality");
        builder.Property(row => row.RatingQuality).HasColumnName("rating_quality");
        builder.Property(row => row.RatingBudget).HasColumnName("rating_budget");
        builder.Property(row => row.ReviewTitle).HasColumnName("review_title").HasMaxLength(180).IsRequired();
        builder.Property(row => row.ReviewText).HasColumnName("review_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.IsPublic).HasColumnName("is_public").HasDefaultValue(true);
        builder.Property(row => row.VerifiedByPlatform).HasColumnName("verified_by_platform").HasDefaultValue(true);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.ProjectId, row.OwnerUserId }).IsUnique();
    }
}
