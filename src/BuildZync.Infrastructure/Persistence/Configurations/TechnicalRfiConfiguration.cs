using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TechnicalRfiConfiguration : IEntityTypeConfiguration<TechnicalRfi>
{
    public void Configure(EntityTypeBuilder<TechnicalRfi> builder)
    {
        builder.ToTable("technical_rfis");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64);
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RaisedByUserId).HasColumnName("raised_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RaisedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AssignedToUserId).HasColumnName("assigned_to_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AssignedToUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RfiNumber).HasColumnName("rfi_number").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Subject).HasColumnName("subject").HasMaxLength(200).IsRequired();
        builder.Property(row => row.QuestionText).HasColumnName("question_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(24).IsRequired();
        builder.Property(row => row.Urgency).HasColumnName("urgency").HasMaxLength(16).HasDefaultValue("Medium").IsRequired();
        builder.Property(row => row.ResponseText).HasColumnName("response_text").HasColumnType("text");
        builder.Property(row => row.RespondedByUserId).HasColumnName("responded_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RespondedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RespondedAt).HasColumnName("responded_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.HasIndex(row => row.RfiNumber).IsUnique();
    }
}
