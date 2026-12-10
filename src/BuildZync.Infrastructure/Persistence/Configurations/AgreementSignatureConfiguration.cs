using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AgreementSignatureConfiguration : IEntityTypeConfiguration<AgreementSignature>
{
    public void Configure(EntityTypeBuilder<AgreementSignature> builder)
    {
        builder.ToTable("agreement_signatures");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.AgreementId).HasColumnName("agreement_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Agreement>().WithMany().HasForeignKey(row => row.AgreementId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SignerUserId).HasColumnName("signer_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.SignerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.SignerRole).HasColumnName("signer_role").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Action).HasColumnName("action").HasMaxLength(32).IsRequired();
        builder.Property(row => row.AgreementVersion).HasColumnName("agreement_version");
        builder.Property(row => row.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64).HasColumnType("char(64)").IsRequired();
        builder.Property(row => row.SignedAt).HasColumnName("signed_at").HasColumnType("timestamptz");
        builder.Property(row => row.IpHash).HasColumnName("ip_hash").HasMaxLength(64).HasColumnType("char(64)");
    }
}
