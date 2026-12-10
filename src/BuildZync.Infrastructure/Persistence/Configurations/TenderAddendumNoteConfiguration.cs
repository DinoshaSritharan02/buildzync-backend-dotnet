using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class TenderAddendumNoteConfiguration : IEntityTypeConfiguration<TenderAddendumNote>
{
    public void Configure(EntityTypeBuilder<TenderAddendumNote> builder)
    {
        builder.ToTable("tender_addendum_notes");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.TenderInvitationId).HasColumnName("tender_invitation_id").HasMaxLength(64);
        builder.HasOne<TenderInvitation>().WithMany().HasForeignKey(row => row.TenderInvitationId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.AuthorUserId).HasColumnName("author_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.AuthorUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.NoteText).HasColumnName("note_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.AttachmentUrl).HasColumnName("attachment_url").HasColumnType("text");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.TenderRoundId).HasColumnName("tender_round_id").HasMaxLength(64).IsRequired();
        builder.HasOne<TenderRound>().WithMany().HasForeignKey(row => row.TenderRoundId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VersionNo).HasColumnName("version_no").HasDefaultValue(1);
    }
}
