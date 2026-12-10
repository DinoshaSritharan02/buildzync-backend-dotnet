using BuildZync.Domain.Modules.ReferenceData;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ServiceCategoryConfiguration : IEntityTypeConfiguration<ServiceCategory>
{
    public void Configure(EntityTypeBuilder<ServiceCategory> builder)
    {
        builder.ToTable("service_categories");
        builder.HasKey(category => category.Id);

        builder.Property(category => category.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(category => category.Code).HasColumnName("code").HasMaxLength(32).IsRequired();
        builder.Property(category => category.NameEn).HasColumnName("name_en").HasMaxLength(100).IsRequired();
        builder.Property(category => category.NameTa).HasColumnName("name_ta").HasMaxLength(100).IsRequired();
        builder.Property(category => category.NameSi).HasColumnName("name_si").HasMaxLength(100).IsRequired();
        builder.Property(category => category.IconName).HasColumnName("icon_name").HasMaxLength(64).IsRequired();
        builder.Property(category => category.IsActive).HasColumnName("is_active").HasDefaultValue(true);
        builder.Property(category => category.DisplayOrder).HasColumnName("display_order").HasDefaultValue(0);

        builder.HasIndex(category => category.Code).IsUnique();
    }
}
