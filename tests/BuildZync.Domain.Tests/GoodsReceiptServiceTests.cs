using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Domain.Tests;

/// <summary>M6-02 — Supervisor-attested GRN; over/short/damaged; PM cannot attest.</summary>
public class GoodsReceiptServiceTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid PoId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid LineId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid SupervisorId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid PmId = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Assigned_Supervisor_Can_Attest_Sound_Receipt()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(100)], "GRN-2026-001",
            new DateOnly(2026, 11, 19), "DN-9", "WP-ND-8941",
            [Line(arrived: 100, accepted: 100, rejected: 0, damaged: 0)],
            Now);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.HasQuantityException);
        Assert.Equal(ReceiptConditionStatus.SoundCondition, result.Value.Receipt.ConditionStatus);
        Assert.Equal(PurchaseOrderStatus.Delivered, result.Value.SuggestedPoStatus);
        Assert.Equal(SupervisorId, result.Value.Receipt.GateKeeperSupervisorUserId);
    }

    [Fact]
    public void Short_Count_Raises_Quantity_Exception()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(100)], "GRN-SHORT",
            new DateOnly(2026, 11, 19), "DN-1", "WP-1",
            [Line(arrived: 80, accepted: 80, rejected: 0, damaged: 0)],
            Now);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value!.HasQuantityException);
        Assert.Equal(QuantityExceptionKind.ShortCount, result.Value.Exceptions[0].Kind);
        Assert.Equal(ReceiptConditionStatus.ShortDelivery, result.Value.Receipt.ConditionStatus);
        Assert.Equal(GrnReviewStatus.ExceptionPending, result.Value.Receipt.ReviewStatus);
        Assert.Equal(PurchaseOrderStatus.PartiallyDelivered, result.Value.SuggestedPoStatus);
        Assert.Equal(80m, result.Value.Exceptions[0].StockAdjustmentQty);
    }

    [Fact]
    public void Over_Count_Raises_Quantity_Exception()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(50)], "GRN-OVER",
            new DateOnly(2026, 11, 19), "DN-2", "WP-2",
            [Line(arrived: 60, accepted: 55, rejected: 5, damaged: 0)],
            Now);

        Assert.True(result.IsSuccess);
        // Damaged/rejected takes precedence in classifier when rejected > 0
        Assert.Contains(result.Value!.Exceptions, e =>
            e.Kind is QuantityExceptionKind.OverCount or QuantityExceptionKind.DamagedOrRejected);
    }

    [Fact]
    public void Pure_Over_Without_Reject_Is_OverCount()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(50)], "GRN-OVER2",
            new DateOnly(2026, 11, 19), "DN-3", "WP-3",
            [Line(arrived: 55, accepted: 55, rejected: 0, damaged: 0)],
            Now);

        Assert.True(result.IsSuccess);
        Assert.Equal(QuantityExceptionKind.OverCount, result.Value!.Exceptions.Single().Kind);
        Assert.Equal(ReceiptConditionStatus.OverDelivery, result.Value.Receipt.ConditionStatus);
    }

    [Fact]
    public void Damaged_Rejected_Raises_Exception_And_Stock_Uses_Accepted_Only()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(100)], "GRN-DMG",
            new DateOnly(2026, 11, 19), "DN-4", "WP-4",
            [Line(arrived: 100, accepted: 90, rejected: 5, damaged: 5)],
            Now, discrepanciesNote: "5 wet bags");

        Assert.True(result.IsSuccess);
        Assert.Equal(QuantityExceptionKind.DamagedOrRejected, result.Value!.Exceptions[0].Kind);
        Assert.Equal(90m, result.Value.Exceptions[0].StockAdjustmentQty);
        Assert.Equal(ReceiptConditionStatus.DamagedRejected, result.Value.Receipt.ConditionStatus);
    }

    [Fact]
    public void Pm_Cannot_Attest_Physical_Grn()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Pm(), Po(), [PoLine(10)], "GRN-PM",
            new DateOnly(2026, 11, 19), "DN", "WP",
            [Line(10, 10, 0, 0)], Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProcurementErrorCode.PmCannotAttestPhysical, result.Error!.Code);
    }

    [Fact]
    public void Unassigned_Supervisor_Cannot_Attest()
    {
        var actor = new ActorContext(
            SupervisorId, ActorRole.SiteSupervisor, OrgId, AssignedProjectIds: [], false);

        var result = GoodsReceiptService.AttestPhysicalReceipt(
            actor, Po(), [PoLine(10)], "GRN-X",
            new DateOnly(2026, 11, 19), "DN", "WP",
            [Line(10, 10, 0, 0)], Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProcurementErrorCode.ActorNotInScope, result.Error!.Code);
    }

    [Fact]
    public void Invalid_Line_Quantities_Are_Rejected()
    {
        var result = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(10)], "GRN-BAD",
            new DateOnly(2026, 11, 19), "DN", "WP",
            [Line(arrived: 10, accepted: 8, rejected: 2, damaged: 2)], Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProcurementErrorCode.InvalidGrn, result.Error!.Code);
    }

    [Fact]
    public void Pm_Can_Resolve_Exception_Without_Changing_Attestor()
    {
        var attested = GoodsReceiptService.AttestPhysicalReceipt(
            Supervisor(), Po(), [PoLine(100)], "GRN-RES",
            new DateOnly(2026, 11, 19), "DN", "WP",
            [Line(80, 80, 0, 0)], Now).Value!;

        var resolved = GoodsReceiptService.ResolveExceptionByPm(
            Pm(), attested.Receipt, "Accept short; backorder remainder");

        Assert.True(resolved.IsSuccess);
        Assert.Equal(GrnReviewStatus.Resolved, resolved.Value!.ReviewStatus);
        Assert.Equal(SupervisorId, resolved.Value.GateKeeperSupervisorUserId);
    }

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ExternalPurchaseOrderBehavior Po() =>
        new(PoId, ProjectId, OrgId, Guid.NewGuid(), "PO-1", Guid.NewGuid(),
            1000, PurchaseOrderStatus.IssuedExternal, new DateOnly(2026, 11, 20), PmId, Now);

    private static PurchaseOrderLineBehavior PoLine(decimal ordered) =>
        new(LineId, PoId, "CEM-50", "OPC Cement 50kg", "Bags", ordered);

    private static MaterialReceiptLineBehavior Line(
        decimal arrived, decimal accepted, decimal rejected, decimal damaged) =>
        new(Guid.NewGuid(), LineId, arrived, accepted, rejected, damaged);
}
