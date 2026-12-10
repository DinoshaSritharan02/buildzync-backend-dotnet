using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class DocumentCommentConfiguration : IEntityTypeConfiguration<DocumentComment>
{
    public void Configure(EntityTypeBuilder<DocumentComment> builder)
    {
        builder.ToTable("document_comments");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.DocumentRevisionId).HasColumnName("document_revision_id").HasMaxLength(64).IsRequired();
        builder.HasOne<DocumentRevision>().WithMany().HasForeignKey(row => row.DocumentRevisionId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SenderUserId).HasColumnName("sender_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SenderUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.PageNumber).HasColumnName("page_number");
        builder.Property(row => row.CommentText).HasColumnName("comment_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.Visibility).HasColumnName("visibility").HasMaxLength(24).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
