using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class AgreementConfiguration : IEntityTypeConfiguration<Agreement>
{
    public void Configure(EntityTypeBuilder<Agreement> builder)
    {
        builder.ToTable("agreements");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.QuotationId).HasColumnName("quotation_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Quotation>().WithMany().HasForeignKey(row => row.QuotationId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.OwnerUserId).HasColumnName("owner_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.OwnerUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ContractRefNo).HasColumnName("contract_ref_no").HasMaxLength(64).IsRequired();
        builder.Property(row => row.AgreedContractSumMinorUnits).HasColumnName("agreed_contract_sum_minor_units").HasColumnType("bigint");
        builder.Property(row => row.RetentionPct).HasColumnName("retention_pct").HasColumnType("numeric(4,2)").HasPrecision(4, 2).HasDefaultValue(5.00m);
        builder.Property(row => row.DefectLiabilityMonths).HasColumnName("defect_liability_months").HasDefaultValue(12);
        builder.Property(row => row.OwnerSigned).HasColumnName("owner_signed").HasDefaultValue(false);
        builder.Property(row => row.OwnerSignedAt).HasColumnName("owner_signed_at").HasColumnType("timestamptz");
        builder.Property(row => row.ContractorSigned).HasColumnName("contractor_signed").HasDefaultValue(false);
        builder.Property(row => row.ContractorSignedAt).HasColumnName("contractor_signed_at").HasColumnType("timestamptz");
        builder.Property(row => row.ContractDocumentUrl).HasColumnName("contract_document_url").HasColumnType("text").IsRequired();
        builder.Property(row => row.Status).HasColumnName("status").HasMaxLength(32).IsRequired();
        builder.Property(row => row.ActivatedAt).HasColumnName("activated_at").HasColumnType("timestamptz");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
        builder.Property(row => row.AgreementVersion).HasColumnName("agreement_version").HasDefaultValue(1);
        builder.Property(row => row.QuotationVersion).HasColumnName("quotation_version").HasDefaultValue(1);
        builder.Property(row => row.OwnerConfirmedByUserId).HasColumnName("owner_confirmed_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.OwnerConfirmedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ContractorConfirmedByUserId).HasColumnName("contractor_confirmed_by_user_id").HasMaxLength(64);
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.ContractorConfirmedByUserId).IsRequired(false).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.DocumentSha256).HasColumnName("document_sha256").HasMaxLength(64).HasColumnType("char(64)");
        builder.Property(row => row.AgreedStartDate).HasColumnName("agreed_start_date").HasColumnType("date");
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamptz");
        builder.Property(row => row.RowVersion).HasColumnName("row_version").HasColumnType("bigint").HasDefaultValue(1L).IsConcurrencyToken();
        builder.HasIndex(row => row.ContractRefNo).IsUnique();
    }
}
