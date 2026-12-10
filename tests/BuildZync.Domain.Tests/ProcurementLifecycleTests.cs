using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Domain.Tests;

/// <summary>M6-01 — material request / PM approval / PO lifecycle; no supplier portal.</summary>
public class ProcurementLifecycleTests
{
    private static readonly Guid ProjectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OrgId = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid TaskId = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid SupervisorId = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid PmId = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid VendorId = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-19T12:00:00Z");

    [Fact]
    public void Request_Approve_IssuePo_Deliver_Close_Fulfill()
    {
        var created = MaterialRequestService.Create(
            Supervisor(), ProjectId, TaskId,
            "OPC Cement", "42.5N 50kg", "Bags", 100m, new DateOnly(2026, 11, 25), Now).Value!;
        Assert.Equal(MaterialRequestStatus.PendingPM, created.Status);

        var approved = MaterialRequestService.ApproveForQuote(Pm(), created, Now.AddHours(1)).Value!;
        Assert.Equal(MaterialRequestStatus.ApprovedForQuote, approved.Status);

        var issued = PurchaseOrderService.Issue(
            Pm(), approved, Vendor(), OrgId, "PO-APX-2026-001",
            450_000_00, new DateOnly(2026, 11, 24), Now.AddHours(2)).Value!;

        Assert.Equal(MaterialRequestStatus.Ordered, issued.MaterialRequest.Status);
        Assert.Equal(PurchaseOrderStatus.IssuedExternal, issued.PurchaseOrder.Status);

        var delivered = PurchaseOrderService.Transition(
            Pm(), issued.PurchaseOrder, PurchaseOrderStatus.Delivered,
            issued.PurchaseOrder.RowVersion).Value!;
        Assert.Equal(PurchaseOrderStatus.Delivered, delivered.Status);

        var closed = PurchaseOrderService.CloseAndFulfill(
            Pm(), delivered, issued.MaterialRequest, delivered.RowVersion).Value!;

        Assert.Equal(PurchaseOrderStatus.Closed, closed.Po.Status);
        Assert.Equal(MaterialRequestStatus.Fulfilled, closed.Request.Status);
    }

    [Fact]
    public void Pm_Can_Reject_Pending_Request()
    {
        var created = MaterialRequestService.Create(
            Supervisor(), ProjectId, TaskId,
            "Rebar", "16mm", "Tons", 2m, new DateOnly(2026, 11, 30), Now).Value!;

        var rejected = MaterialRequestService.Reject(Pm(), created, "Use stock first");
        Assert.True(rejected.IsSuccess);
        Assert.Equal(MaterialRequestStatus.Rejected, rejected.Value!.Status);
    }

    [Fact]
    public void Cannot_Issue_Po_Before_Approval()
    {
        var created = MaterialRequestService.Create(
            Supervisor(), ProjectId, TaskId,
            "Sand", "River", "m3", 10m, new DateOnly(2026, 11, 22), Now).Value!;

        var result = PurchaseOrderService.Issue(
            Pm(), created, Vendor(), OrgId, "PO-X", 1, new DateOnly(2026, 11, 21), Now);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProcurementErrorCode.InvalidRequestState, result.Error!.Code);
    }

    [Fact]
    public void Invalid_Po_Transition_Is_Rejected()
    {
        var po = IssuedPo().PurchaseOrder;
        var result = PurchaseOrderService.Transition(
            Pm(), po, PurchaseOrderStatus.Closed, po.RowVersion);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProcurementErrorCode.InvalidPoState, result.Error!.Code);
    }

    [Fact]
    public void Stale_Po_RowVersion_Is_Rejected()
    {
        var po = IssuedPo().PurchaseOrder;
        var result = PurchaseOrderService.Transition(
            Pm(), po, PurchaseOrderStatus.Delivered, expectedRowVersion: po.RowVersion - 1);

        Assert.False(result.IsSuccess);
        Assert.Equal(ProcurementErrorCode.StaleRevision, result.Error!.Code);
    }

    [Fact]
    public void Supplier_Login_Or_Portal_Is_Denied()
    {
        var denied = ProcurementActorScope.RejectSupplierLoginOrPortal(Guid.NewGuid());
        Assert.False(denied.IsSuccess);
        Assert.Equal(ProcurementErrorCode.SupplierLoginDenied, denied.Error!.Code);
        Assert.Null(typeof(ExternalVendor).GetProperty("UserId"));
        Assert.Null(typeof(ExternalVendorBehavior).GetProperty("UserId"));
    }

    [Fact]
    public void Supervisor_Cannot_Approve_Or_Issue_Po()
    {
        var created = MaterialRequestService.Create(
            Supervisor(), ProjectId, TaskId,
            "Tiles", "600x600", "Boxes", 20m, new DateOnly(2026, 12, 1), Now).Value!;

        var approve = MaterialRequestService.ApproveForQuote(Supervisor(), created, Now);
        Assert.False(approve.IsSuccess);
        Assert.Equal(ProcurementErrorCode.ActorNotInScope, approve.Error!.Code);
    }

    private static PurchaseOrderIssueResult IssuedPo()
    {
        var created = MaterialRequestService.Create(
            Supervisor(), ProjectId, TaskId,
            "Cement", "OPC", "Bags", 50m, new DateOnly(2026, 11, 25), Now).Value!;
        var approved = MaterialRequestService.ApproveForQuote(Pm(), created, Now).Value!;
        return PurchaseOrderService.Issue(
            Pm(), approved, Vendor(), OrgId, "PO-TEST-1", 1000, new DateOnly(2026, 11, 24), Now).Value!;
    }

    private static ActorContext Supervisor() =>
        new(SupervisorId, ActorRole.SiteSupervisor, OrgId, [ProjectId], false);

    private static ActorContext Pm() =>
        new(PmId, ActorRole.ContractorPm, OrgId, [ProjectId], false);

    private static ExternalVendorBehavior Vendor() =>
        new(VendorId, OrgId, "Tokyo Cement", "Sales Desk", "+94112345678", "Cement", true);
}
