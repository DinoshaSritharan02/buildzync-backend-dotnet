using BuildZync.Domain.Modules.Commercial;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Reads the compiled EF money model only. It does not open a connection or invent a tax rule.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M6SchemaGovernanceTests
{
    [Fact]
    public void Money_columns_stay_integer_minor_units_except_documented_rate_scales()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=9;Database=m6_schema_model_only;Username=model;Password=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var money = model.GetEntityTypes()
            .SelectMany(entity => entity.GetProperties().Select(property => (Entity: entity, Property: property)))
            .Where(item => item.Property.Name.EndsWith("MinorUnits", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(money);
        Assert.DoesNotContain(
            money,
            item => item.Property.ClrType == typeof(double)
                || item.Property.ClrType == typeof(float)
                || item.Property.ClrType == typeof(double?)
                || item.Property.ClrType == typeof(float?));

        var decimalRates = money
            .Where(item => item.Property.ClrType == typeof(decimal) || item.Property.ClrType == typeof(decimal?))
            .Select(item => item.Entity.GetTableName() + "." + item.Property.GetColumnName())
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            ["purchase_order_lines.unit_rate_minor_units", "variation_line_items.unit_rate_minor_units"],
            decimalRates);
        Assert.All(
            money.Where(item => item.Property.ClrType == typeof(decimal)),
            item => Assert.Equal("numeric(18,4)", item.Property.GetColumnType()));
        Assert.All(
            money.Where(item => item.Property.ClrType == typeof(long) || item.Property.ClrType == typeof(long?)),
            item => Assert.Equal("bigint", item.Property.GetColumnType()));

        var quoteLine = model.FindEntityType(typeof(QuotationLineItem))!;
        Assert.True(quoteLine.FindProperty("AmountMinorUnits")!.IsNullable);
        Assert.True(quoteLine.FindProperty("RateMinorUnits")!.IsNullable);
        Assert.Contains(
            quoteLine.GetCheckConstraints(),
            check => check.Name == "ck_quotation_line_items_amount_minor_units");

        var project = model.FindEntityType(typeof(Project))!;
        Assert.True(project.FindProperty("BaselineBudgetMinorUnits")!.IsNullable);
        Assert.False(project.FindProperty("ApprovedContractMinorUnits")!.IsNullable);
        Assert.False(project.FindProperty("TotalPaidMinorUnits")!.IsNullable);

        var claim = model.FindEntityType(typeof(MilestoneClaim))!;
        Assert.Contains(claim.GetCheckConstraints(), check => check.Name == "ck_milestone_claims_total_claimed_minor_units");
        Assert.Contains(claim.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "ClaimNumber"));
        Assert.DoesNotContain(claim.GetForeignKeys(), foreignKey => foreignKey.Properties.Count > 1);
        Assert.True(claim.FindProperty("RowVersion")!.IsConcurrencyToken);

        var claimLine = model.FindEntityType(typeof(ClaimLineItem))!;
        Assert.DoesNotContain(claimLine.GetIndexes(), index => index.IsUnique);
        Assert.Null(model.FindEntityType(typeof(BuildZync.Domain.Modules.Finance.ClaimLineItem)));

        var payment = model.FindEntityType(typeof(ExternalPaymentRecord))!;
        Assert.Contains(payment.GetCheckConstraints(), check => check.Name == "ck_external_payment_records_amount_paid_minor_units");
        Assert.Contains(
            payment.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name).SequenceEqual(["ClaimId", "PaymentRef"]));
        Assert.NotNull(payment.FindProperty("SlipImageUrl"));

        var allocation = model.FindEntityType(typeof(PaymentAllocation))!;
        Assert.Contains(
            allocation.GetCheckConstraints(),
            check => check.Name == "ck_payment_allocations_allocated_amount_minor_units");
        Assert.Contains(
            allocation.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name).SequenceEqual(["PaymentEventId", "ClaimId"]));

        var poLine = model.FindEntityType(typeof(PurchaseOrderLine))!;
        Assert.Contains(
            poLine.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name).SequenceEqual(["PurchaseOrderId", "ItemCode"])
                && index.GetFilter() == "item_code IS NOT NULL");

        var invitationDoc = model.FindEntityType(typeof(TenderInvitationDocument))!;
        Assert.Contains(
            invitationDoc.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name).SequenceEqual(["TenderInvitationId", "ProjectAttachmentId"]));

        var adjustment = model.FindEntityType(typeof(ContractAdjustmentEntry))!;
        Assert.Contains(
            adjustment.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name)
                    .SequenceEqual(["ProjectId", "SourceType", "SourceId"]));

        var order = model.FindEntityType(typeof(ExternalPurchaseOrder))!;
        Assert.Contains(order.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "PoNumber"));
        var receipt = model.FindEntityType(typeof(MaterialReceipt))!;
        Assert.Contains(receipt.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "GrnNumber"));
        var receiptLine = model.FindEntityType(typeof(MaterialReceiptLine))!;
        Assert.DoesNotContain(receiptLine.GetProperties(), property => property.Name.EndsWith("MinorUnits", StringComparison.Ordinal));

        var variation = model.FindEntityType(typeof(VariationRequest))!;
        Assert.Empty(variation.GetCheckConstraints());
        Assert.Contains(variation.GetIndexes(), index => index.IsUnique && index.Properties.Any(property => property.Name == "RequestCode"));
    }
}
