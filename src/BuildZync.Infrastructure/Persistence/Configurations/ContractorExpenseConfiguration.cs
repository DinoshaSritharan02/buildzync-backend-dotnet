using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Infrastructure.Persistence.Configurations;

public class ContractorExpenseConfiguration : IEntityTypeConfiguration<ContractorExpense>
{
    public void Configure(EntityTypeBuilder<ContractorExpense> builder)
    {
        builder.ToTable("contractor_expenses");

        builder.HasKey(row => row.Id);

        builder.Property(row => row.Id).HasColumnName("id").HasMaxLength(64).IsRequired();
        builder.Property(row => row.ProjectId).HasColumnName("project_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Project>().WithMany().HasForeignKey(row => row.ProjectId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.MilestoneId).HasColumnName("milestone_id").HasMaxLength(64);
        builder.Property(row => row.OrgId).HasColumnName("org_id").HasMaxLength(64).IsRequired();
        builder.HasOne<Organisation>().WithMany().HasForeignKey(row => row.OrgId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.ExpenseDate).HasColumnName("expense_date").HasColumnType("date");
        builder.Property(row => row.Category).HasColumnName("category").HasMaxLength(64).IsRequired();
        builder.Property(row => row.Description).HasColumnName("description").HasMaxLength(255).IsRequired();
        builder.Property(row => row.AmountMinorUnits).HasColumnName("amount_minor_units").HasColumnType("bigint");
        builder.Property(row => row.PaymentMode).HasColumnName("payment_mode").HasMaxLength(32).IsRequired();
        builder.Property(row => row.PaidTo).HasColumnName("paid_to").HasMaxLength(150).IsRequired();
        builder.Property(row => row.ReceiptUrl).HasColumnName("receipt_url").HasColumnType("text");
        builder.Property(row => row.LoggedByUserId).HasColumnName("logged_by_user_id").HasMaxLength(64).IsRequired();
        builder.HasOne<User>().WithMany().HasForeignKey(row => row.LoggedByUserId).IsRequired(true).OnDelete(DeleteBehavior.NoAction);
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").HasColumnType("timestamptz");
    }
}
