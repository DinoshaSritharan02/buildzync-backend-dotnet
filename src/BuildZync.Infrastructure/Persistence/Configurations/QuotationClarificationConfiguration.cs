using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class QuotationClarificationConfiguration : IEntityTypeConfiguration<QuotationClarification>
{
    public void Configure(EntityTypeBuilder<QuotationClarification> builder)
    {
        builder.ToTable("quotation_clarifications");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.QuotationId).HasColumnName("quotation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Quotation>().WithMany().HasForeignKey(row => row.QuotationId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SenderUserId).HasColumnName("sender_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SenderUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.RecipientUserId).HasColumnName("recipient_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.RecipientUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MessageText).HasColumnName("message_text").HasColumnType("text").IsRequired();
        builder.Property(row => row.AttachmentUrl).HasColumnName("attachment_url").HasColumnType("text");
        builder.Property(row => row.SentAt).HasColumnName("sent_at").HasColumnType("timestamptz");
    }
}
