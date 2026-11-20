using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ExternalVendorConfiguration : IEntityTypeConfiguration<ExternalVendor>
{
    public void Configure(EntityTypeBuilder<ExternalVendor> builder)
    {
        builder.ToTable("external_vendors");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.VendorName).HasColumnName("vendor_name").HasMaxLength(200).IsRequired();
        builder.Property(row => row.ContactPerson).HasColumnName("contact_person").HasMaxLength(150).IsRequired();
        builder.Property(row => row.Phone).HasColumnName("phone").HasMaxLength(32).IsRequired();
        builder.Property(row => row.Email).HasColumnName("email").HasMaxLength(180);
        builder.Property(row => row.Address).HasColumnName("address").HasColumnType("text").IsRequired();
        builder.Property(row => row.TaxRegNo).HasColumnName("tax_reg_no").HasMaxLength(64);
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(80).IsRequired();
        builder.Property(row => row.Rating).HasColumnName("rating").HasColumnType("numeric(3,2)").HasPrecision(3, 2).HasDefaultValue(4.50m);
        builder.Property(row => row.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
