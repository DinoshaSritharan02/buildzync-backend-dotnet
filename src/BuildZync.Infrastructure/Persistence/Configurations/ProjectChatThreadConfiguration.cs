using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectChatThreadConfiguration : IEntityTypeConfiguration<ProjectChatThread>
{
    public void Configure(EntityTypeBuilder<ProjectChatThread> builder)
    {
        builder.ToTable("project_chat_threads");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ThreadKind).HasColumnName("thread_kind").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Visibility).HasColumnName("visibility").HasMaxLength(32).IsRequired();
        builder.Property(row => row.CreatedByUserId).HasColumnName("created_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.CreatedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
