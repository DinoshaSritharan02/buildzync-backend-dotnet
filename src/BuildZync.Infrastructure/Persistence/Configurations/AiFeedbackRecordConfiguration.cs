using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AiFeedbackRecordConfiguration : IEntityTypeConfiguration<AiFeedbackRecord>
{
    public void Configure(EntityTypeBuilder<AiFeedbackRecord> builder)
    {
        builder.ToTable("ai_feedback_records");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OutputId).HasColumnName("output_id").HasMaxLength(64).IsRequired();
        builder.HasOne<AiGeneratedOutput>().WithMany().HasForeignKey(row => row.OutputId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64);
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64);
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ReviewerUserId).HasColumnName("reviewer_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ReviewerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.Decision).HasColumnName("decision").HasMaxLength(24).IsRequired();
        builder.Property(row => row.FeedbackCategory).HasColumnName("feedback_category").HasMaxLength(40);
        builder.Property(row => row.FeedbackText).HasColumnName("feedback_text").HasColumnType("text");
        builder.Property(row => row.RevisedPayloadJson).HasColumnName("revised_payload_json").HasColumnType("jsonb");
        builder.Property(row => row.AdoptedDomainType).HasColumnName("adopted_domain_type").HasMaxLength(48);
        builder.Property(row => row.AdoptedDomainId).HasColumnName("adopted_domain_id").HasMaxLength(64);
        builder.Property(row => row.ReviewedAt).HasColumnName("reviewed_at").HasColumnType("timestamptz");
        builder.HasIndex(row => new { row.OutputId, row.ReviewedAt }).IsDescending(false, true);
    }
}
