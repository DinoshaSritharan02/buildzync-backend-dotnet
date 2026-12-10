using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ProjectChatMessageConfiguration : IEntityTypeConfiguration<ProjectChatMessage>
{
    public void Configure(EntityTypeBuilder<ProjectChatMessage> builder)
    {
        builder.ToTable("project_chat_messages");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ThreadId).HasColumnName("thread_id").HasMaxLength(64).IsRequired();
        builder.HasOne<ProjectChatThread>().WithMany().HasForeignKey(row => row.ThreadId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SenderUserId).HasColumnName("sender_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SenderUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.BodyText).HasColumnName("body_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.SourceLocale).HasColumnName("source_locale").HasMaxLength(8);
        builder.Property(row => row.AiTranslationJson).HasColumnName("ai_translation_json").HasColumnType("jsonb");
        builder.Property(row => row.ClientMetaJson).HasColumnName("client_meta_json").HasColumnType("jsonb");
        builder.Property(row => row.AttachmentFileId).HasColumnName("attachment_file_id").HasMaxLength(64);
        builder.HasOne<FileAsset>().WithMany().HasForeignKey(row => row.AttachmentFileId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SentAt).HasColumnName("sent_at").HasColumnType("timestamptz");
    }
}
