using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class OrganisationConfiguration : IEntityTypeConfiguration<Organisation>
{
    public void Configure(EntityTypeBuilder<Organisation> builder)
    {
        builder.ToTable("organisations", table =>
        {
            table.HasCheckConstraint(
                "ck_organisations_on_time_rate_pct",
                "on_time_rate_pct IS NULL OR (on_time_rate_pct >= 0 AND on_time_rate_pct <= 100)");

            table.HasCheckConstraint(
                "ck_organisations_rating_avg",
                "rating_avg IS NULL OR (rating_avg >= 1.00 AND rating_avg <= 5.00)");
        });

        builder.HasKey(organisation => organisation.Id);

        builder.Property(organisation => organisation.Id)
            .HasColumnName("id")
            .HasMaxLength(64)
            .IsRequired();

        builder.Property(organisation => organisation.OwnerPmUserId)
            .HasColumnName("owner_pm_user_id")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasOne<User>()
            .WithMany()
            .HasForeignKey(organisation => organisation.OwnerPmUserId)
            .IsRequired()
            .OnDelete(DeleteBehavior.NoAction);

        builder.Property(organisation => organisation.LegalName)
            .HasColumnName("legal_name")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(organisation => organisation.TradingName)
            .HasColumnName("trading_name")
            .HasMaxLength(200)
            .IsRequired();

        builder.Property(organisation => organisation.BusinessRegNo)
            .HasColumnName("business_reg_no")
            .HasMaxLength(64)
            .IsRequired();

        builder.HasIndex(organisation => organisation.BusinessRegNo)
            .IsUnique();

        builder.Property(organisation => organisation.CidaGrade)
            .HasColumnName("cida_grade")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(organisation => organisation.CidaRegNo)
            .HasColumnName("cida_reg_no")
            .HasMaxLength(64);

        builder.Property(organisation => organisation.CidaSpecialty)
            .HasColumnName("cida_specialty")
            .HasMaxLength(120);

        builder.Property(organisation => organisation.CidaExpiresAt)
            .HasColumnName("cida_expires_at")
            .HasColumnType("date");

        builder.Property(organisation => organisation.LocationSummary)
            .HasColumnName("location_summary")
            .HasMaxLength(120)
            .IsRequired();

        builder.Property(organisation => organisation.HeadOfficeAddress)
            .HasColumnName("head_office_address")
            .IsRequired();

        builder.Property(organisation => organisation.ServiceCategories)
            .HasColumnName("service_categories")
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(organisation => organisation.ServiceDistricts)
            .HasColumnName("service_districts")
            .HasColumnType("jsonb")
            .IsRequired();

        builder.Property(organisation => organisation.ExperienceYears)
            .HasColumnName("experience_years")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(organisation => organisation.OnTimeRatePct)
            .HasColumnName("on_time_rate_pct");

        builder.Property(organisation => organisation.RatingAvg)
            .HasColumnName("rating_avg")
            .HasColumnType("numeric(3,2)")
            .HasPrecision(3, 2);

        builder.Property(organisation => organisation.ReviewCount)
            .HasColumnName("review_count")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(organisation => organisation.CompletedBuildsCount)
            .HasColumnName("completed_builds_count")
            .HasDefaultValue(0)
            .IsRequired();

        builder.Property(organisation => organisation.Bio)
            .HasColumnName("bio");

        builder.Property(organisation => organisation.ThumbnailUrl)
            .HasColumnName("thumbnail_url");

        builder.Property(organisation => organisation.CoverImageUrl)
            .HasColumnName("cover_image_url");

        builder.Property(organisation => organisation.VerificationState)
            .HasColumnName("verification_state")
            .HasMaxLength(32)
            .IsRequired();

        builder.Property(organisation => organisation.VerificationTier)
            .HasColumnName("verification_tier")
            .HasMaxLength(32)
            .HasDefaultValue("None")
            .IsRequired();

        builder.Property(organisation => organisation.AccountStatus)
            .HasColumnName("account_status")
            .HasMaxLength(24)
            .HasDefaultValue("Active")
            .IsRequired();

        builder.Property(organisation => organisation.VerifiedScopeLabel)
            .HasColumnName("verified_scope_label")
            .HasMaxLength(200);

        builder.Property(organisation => organisation.VerificationExpiresAt)
            .HasColumnName("verification_expires_at")
            .HasColumnType("date");

        builder.Property(organisation => organisation.FeaturedOnLanding)
            .HasColumnName("featured_on_landing")
            .HasDefaultValue(false)
            .IsRequired();

        builder.Property(organisation => organisation.CreatedAt)
            .HasColumnName("created_at")
            .HasColumnType("timestamptz")
            .IsRequired();
    }
}
