using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectActivationOutboxEventConfiguration : IEntityTypeConfiguration<ProjectActivationOutboxEvent>
{
    public void Configure(EntityTypeBuilder<ProjectActivationOutboxEvent> builder)
    {
        builder.ToTable("project_activation_outbox");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.EventId).HasColumnName("event_id").HasMaxLength(128).IsRequired();
        builder.Property(row => row.SchemaVersion).HasColumnName("schema_version").HasDefaultValue(1).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired().OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AgreementId).HasColumnName("agreement_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Agreement>().WithMany().HasForeignKey(row => row.AgreementId).IsRequired().OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AgreementVersion).HasColumnName("agreement_version").IsRequired();
        builder.Property(row => row.QuotationId).HasColumnName("quotation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Quotation>().WithMany().HasForeignKey(row => row.QuotationId).IsRequired().OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.QuotationVersion).HasColumnName("quotation_version").IsRequired();
        builder.Property(row => row.PayloadJson).HasColumnName("payload_json").HasColumnType("jsonb").IsRequired();
        builder.Property(row => row.OccurredAt).HasColumnName("occurred_at").HasColumnType("timestamptz").IsRequired();
        builder.Property(row => row.PublishedAt).HasColumnName("published_at").HasColumnType("timestamptz");
        builder.Property(row => row.DeliveryAttempts).HasColumnName("delivery_attempts").HasDefaultValue(0).IsRequired();

        builder.HasIndex(row => row.EventId).IsUnique();
        builder.HasIndex(row => row.ProjectId).IsUnique();
    }
}
