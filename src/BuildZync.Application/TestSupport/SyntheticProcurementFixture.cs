using BuildZync.Domain.Modules.Procurement;

namespace BuildZync.Application.TestSupport;

/// <summary>Synthetic procurement graph for HTTP integration (Testing fixtures only).</summary>
public static class SyntheticProcurementFixture
{
    public static readonly Guid PendingRequestId =
        Guid.Parse("d1111111-1111-4111-8111-111111111111");

    public static readonly Guid OrderedRequestId =
        Guid.Parse("d2222222-2222-4222-8222-222222222222");

    public static readonly Guid ReadyForPoRequestId =
        Guid.Parse("d6666666-6666-4666-8666-666666666666");

    public static readonly Guid VendorId =
        Guid.Parse("d3333333-3333-4333-8333-333333333333");

    public static readonly Guid IssuedPoId =
        Guid.Parse("d4444444-4444-4444-8444-444444444444");

    public static readonly Guid IssuedPoLineId =
        Guid.Parse("d5555555-5555-4555-8555-555555555555");

    public static IReadOnlyList<ExternalVendorBehavior> SeedVendors { get; } =
    [
        new(
            VendorId,
            SyntheticFixtureIds.OrganisationId,
            "Lanka Cement Supplies",
            "Ruwan Fernando",
            "+94771234567",
            "Cement",
            IsActive: true,
            Email: "orders@lankacement.example")
    ];

    public static IReadOnlyList<MaterialRequestBehavior> SeedRequests { get; } =
    [
        new(
            PendingRequestId,
            SyntheticFixtureIds.ProjectId,
            SyntheticPlanningFixture.FoundationSlabTaskId,
            SyntheticFixtureIds.SupervisorUserId,
            "Ready-mix concrete C30",
            "C30 / 20mm aggregate",
            "m3",
            12m,
            new DateOnly(2026, 12, 1),
            MaterialRequestStatus.PendingPM,
            DateTimeOffset.Parse("2026-11-22T08:00:00Z")),
        new(
            OrderedRequestId,
            SyntheticFixtureIds.ProjectId,
            SyntheticPlanningFixture.FoundationColumnTaskId,
            SyntheticFixtureIds.SupervisorUserId,
            "TMT steel bars 16mm",
            "Grade 500",
            "kg",
            850m,
            new DateOnly(2026, 11, 30),
            MaterialRequestStatus.Ordered,
            DateTimeOffset.Parse("2026-11-21T08:00:00Z"),
            ReviewedByPmUserId: SyntheticFixtureIds.ContractorPmUserId),
        new(
            ReadyForPoRequestId,
            SyntheticFixtureIds.ProjectId,
            SyntheticPlanningFixture.SuperstructureBeamTaskId,
            SyntheticFixtureIds.SupervisorUserId,
            "Formwork plywood 18mm",
            "Marine grade",
            "sheet",
            40m,
            new DateOnly(2026, 12, 5),
            MaterialRequestStatus.ApprovedForQuote,
            DateTimeOffset.Parse("2026-11-22T10:00:00Z"),
            ReviewedByPmUserId: SyntheticFixtureIds.ContractorPmUserId)
    ];

    public static ExternalPurchaseOrderBehavior SeedIssuedPo { get; } =
        new(
            IssuedPoId,
            SyntheticFixtureIds.ProjectId,
            SyntheticFixtureIds.OrganisationId,
            VendorId,
            "PO-COL-0001",
            OrderedRequestId,
            TotalAmountMinorUnits: 2_500_000_00L,
            PurchaseOrderStatus.IssuedExternal,
            new DateOnly(2026, 11, 28),
            SyntheticFixtureIds.ContractorPmUserId,
            DateTimeOffset.Parse("2026-11-21T12:00:00Z"));

    public static IReadOnlyList<PurchaseOrderLineBehavior> SeedPoLines { get; } =
    [
        new(
            IssuedPoLineId,
            IssuedPoId,
            "STL-16",
            "TMT steel bars 16mm",
            "kg",
            850m)
    ];
}
