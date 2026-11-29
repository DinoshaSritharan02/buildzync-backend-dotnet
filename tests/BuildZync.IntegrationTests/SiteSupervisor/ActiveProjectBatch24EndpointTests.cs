using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-24 HTTP: vendors, supervisor PO list, PO receipts, daily by-id,
/// machinery detail, muster verify, claim payment-allocations.
/// </summary>
[Trait("Stakeholder", "SiteSupervisor")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectBatch24EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Create_And_Get_External_Vendor()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var create = await pm.PostAsJsonAsync(
            "/v1/contractor/vendors",
            new ExternalVendorCreateRequest(
                "Southern Steel Traders",
                "Steel",
                "Nimal Silva",
                "+94770001122",
                "orders@southernsteel.example"));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var created = JsonSerializer.Deserialize<ExternalVendorSummaryDto>(createBody, JsonOptions)!;
        Assert.Equal("Southern Steel Traders", created.VendorName);
        Assert.Equal("Steel", created.Category);
        Assert.DoesNotContain("phone", createBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", createBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("userId", createBody, StringComparison.OrdinalIgnoreCase);

        var get = await pm.GetAsync($"/v1/contractor/vendors/{created.VendorId}");
        var getBody = await get.Content.ReadAsStringAsync();
        Assert.True(get.StatusCode == HttpStatusCode.OK, getBody);
        Assert.Equal(
            created.VendorId,
            JsonSerializer.Deserialize<ExternalVendorSummaryDto>(getBody, JsonOptions)!.VendorId);
    }

    [Fact]
    public async Task Supervisor_Lists_Pos_With_Amounts_Redacted_And_Po_Receipts()
    {
        await using var factory = CreateFixtureHost();
        using var supervisor = CreateClient(factory);
        AddActor(supervisor, SyntheticFixtureIds.SupervisorUserId);

        var list = await supervisor.GetAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        var items = JsonSerializer.Deserialize<List<PurchaseOrderSummaryDto>>(listBody, JsonOptions);
        Assert.NotNull(items);
        Assert.Contains(items!, po => po.PurchaseOrderId == SyntheticProcurementFixture.IssuedPoId);
        Assert.All(items!, po => Assert.Equal(0, po.TotalAmountMinorUnits));

        var receive = await supervisor.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/receive-grn",
            new GoodsReceiptRequest(
                "GRN-B24-01",
                new DateOnly(2026, 11, 24),
                "DN-B24",
                "WP-CAB-01",
                [
                    new GoodsReceiptLineRequest(
                        SyntheticProcurementFixture.IssuedPoLineId,
                        ArrivedQty: 850m,
                        AcceptedQty: 850m,
                        RejectedQty: 0m,
                        DamagedQty: 0m,
                        Notes: null)
                ],
                DiscrepanciesNote: null));
        var receiveBody = await receive.Content.ReadAsStringAsync();
        Assert.True(receive.StatusCode == HttpStatusCode.OK, receiveBody);
        var receipt = JsonSerializer.Deserialize<MaterialReceiptSummaryDto>(receiveBody, JsonOptions)!;

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);
        var receipts = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/receipts");
        var receiptsBody = await receipts.Content.ReadAsStringAsync();
        Assert.True(receipts.StatusCode == HttpStatusCode.OK, receiptsBody);
        var linked = JsonSerializer.Deserialize<List<MaterialReceiptSummaryDto>>(receiptsBody, JsonOptions);
        Assert.NotNull(linked);
        Assert.Contains(linked!, r => r.ReceiptId == receipt.ReceiptId);
    }

    [Fact]
    public async Task Get_Daily_Report_By_Id_And_Machinery_Detail()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var report = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.PublishedReportId}");
        var reportBody = await report.Content.ReadAsStringAsync();
        Assert.True(report.StatusCode == HttpStatusCode.OK, reportBody);
        Assert.Equal(
            SyntheticDailyReportFixture.PublishedReportId,
            JsonSerializer.Deserialize<DailyReportDetailDto>(reportBody, JsonOptions)!.ReportId);

        var register = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/machinery-rentals",
            new MachineryRentalRegisterRequest(
                "Tower crane 5t",
                SyntheticProcurementFixture.VendorId,
                new DateOnly(2026, 11, 20),
                DailyRateMinorUnits: 75_000_00L,
                OperatorIncluded: true));
        var registerBody = await register.Content.ReadAsStringAsync();
        Assert.True(register.StatusCode == HttpStatusCode.OK, registerBody);
        var rental = JsonSerializer.Deserialize<MachineryRentalDto>(registerBody, JsonOptions)!;

        var get = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/machinery-rentals/{rental.RentalId}");
        var getBody = await get.Content.ReadAsStringAsync();
        Assert.True(get.StatusCode == HttpStatusCode.OK, getBody);
        Assert.Equal(
            rental.RentalId,
            JsonSerializer.Deserialize<MachineryRentalDto>(getBody, JsonOptions)!.RentalId);
        Assert.Equal(75_000_00L, JsonSerializer.Deserialize<MachineryRentalDto>(getBody, JsonOptions)!.DailyRateMinorUnits);
    }

    [Fact]
    public async Task Muster_Verify_And_Payment_Allocations_After_Verify()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var verifyMuster = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/attendance/muster/verify",
            new AttendanceMusterVerifyRequest(SyntheticAttendanceFixture.SeedMusterDate));
        var musterBody = await verifyMuster.Content.ReadAsStringAsync();
        Assert.True(verifyMuster.StatusCode == HttpStatusCode.OK, musterBody);
        var muster = JsonSerializer.Deserialize<AttendanceMusterVerifyReceiptDto>(musterBody, JsonOptions)!;
        Assert.Equal(SyntheticAttendanceFixture.SeedMusterDate, muster.Date);
        Assert.True(muster.PresentCount >= 1);
        Assert.True(muster.RecordCount >= 1);

        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);
        var submit = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/bank-remittance",
            new BankRemittanceRequest(
                "REF-B24-ALLOC",
                "BankTransfer",
                "Commercial Bank",
                1_000_000_00L,
                new DateOnly(2026, 11, 25),
                "org/proj/slips/b24-alloc.pdf"));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        var proof = JsonSerializer.Deserialize<PaymentProofSummaryDto>(submitBody, JsonOptions)!;

        var verify = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/verify-remittance",
            new VerifyRemittanceRequest(proof.PaymentRecordId, 1_000_000_00L, "Cleared"));
        var verifyBody = await verify.Content.ReadAsStringAsync();
        Assert.True(verify.StatusCode == HttpStatusCode.OK, verifyBody);

        var allocations = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.ApprovedClaimId}/payment-allocations");
        var allocationsBody = await allocations.Content.ReadAsStringAsync();
        Assert.True(allocations.StatusCode == HttpStatusCode.OK, allocationsBody);
        var rows = JsonSerializer.Deserialize<List<PaymentAllocationDto>>(allocationsBody, JsonOptions);
        Assert.NotNull(rows);
        Assert.NotEmpty(rows!);
        Assert.Contains(rows!, a => a.ClaimId == SyntheticClaimFixture.ApprovedClaimId && a.AllocatedAmountMinorUnits == 1_000_000_00L);
    }

    private static void AddActor(HttpClient client, Guid userId) =>
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            userId.ToString());

    private static WebApplicationFactory<Program> CreateFixtureHost() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "true");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
}
