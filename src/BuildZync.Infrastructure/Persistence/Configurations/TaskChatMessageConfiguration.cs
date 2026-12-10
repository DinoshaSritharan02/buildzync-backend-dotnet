using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TaskChatMessageConfiguration : IEntityTypeConfiguration<TaskChatMessage>
{
    public void Configure(EntityTypeBuilder<TaskChatMessage> builder)
    {
        builder.ToTable("task_chat_messages");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TaskId).HasColumnName("task_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectTask>().WithMany().HasForeignKey(row => row.TaskId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SenderUserId).HasColumnName("sender_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SenderUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SenderRole).HasColumnName("sender_role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.MessageText).HasColumnName("message_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.PhotoUrl).HasColumnName("photo_url").HasColumnType("text");
        builder.Property(row => row.IsDefectClarification).HasColumnName("is_defect_clarification").HasDefaultValue(false);
        builder.Property(row => row.SentAt).HasColumnName("sent_at").HasColumnType("timestamptz");
    }
}
