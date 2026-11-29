using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-7 HTTP: material request â†’ PM review â†’ external PO â†’ Supervisor GRN (+ exception resolve).
/// </summary>
[Trait("Stakeholder", "SiteSupervisor")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectProcurementEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task ListMaterialRequests_Shows_Seeded()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/materials/requests");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var items = JsonSerializer.Deserialize<List<MaterialRequestSummaryDto>>(body, JsonOptions);
        Assert.NotNull(items);
        Assert.Equal(3, items!.Count);
        Assert.Contains(items, i => i.MaterialRequestId == SyntheticProcurementFixture.PendingRequestId);
    }

    [Fact]
    public async Task Create_Then_Approve_Then_Issue_Po()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var create = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/materials/requests",
            new MaterialRequestCreateRequest(
                SyntheticPlanningFixture.FoundationSlabTaskId,
                "Binding wire",
                "1.6mm annealed",
                "kg",
                50m,
                new DateOnly(2026, 12, 10)));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var created = JsonSerializer.Deserialize<MaterialRequestSummaryDto>(createBody, JsonOptions)!;
        Assert.Equal("PendingPM", created.Status);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var approve = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/materials/requests/{created.MaterialRequestId}/review",
            new MaterialRequestReviewRequest("Approve"));
        var approveBody = await approve.Content.ReadAsStringAsync();
        Assert.True(approve.StatusCode == HttpStatusCode.OK, approveBody);
        Assert.Equal(
            "ApprovedForQuote",
            JsonSerializer.Deserialize<MaterialRequestSummaryDto>(approveBody, JsonOptions)!.Status);

        var issue = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders",
            new PurchaseOrderIssueRequest(
                created.MaterialRequestId,
                SyntheticProcurementFixture.VendorId,
                "PO-COL-0099",
                150_000_00L,
                new DateOnly(2026, 12, 12)));
        var issueBody = await issue.Content.ReadAsStringAsync();
        Assert.True(issue.StatusCode == HttpStatusCode.OK, issueBody);
        var po = JsonSerializer.Deserialize<PurchaseOrderSummaryDto>(issueBody, JsonOptions)!;
        Assert.Equal("IssuedExternal", po.Status);
        Assert.Equal("PO-COL-0099", po.PoNumber);
        Assert.DoesNotContain("UserId", issueBody.Replace("IssuedByUserId", "", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Issue_Po_From_Seed_ReadyForPo_Request()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var issue = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders",
            new PurchaseOrderIssueRequest(
                SyntheticProcurementFixture.ReadyForPoRequestId,
                SyntheticProcurementFixture.VendorId,
                "PO-COL-0002",
                800_000_00L,
                new DateOnly(2026, 12, 8)));
        var body = await issue.Content.ReadAsStringAsync();
        Assert.True(issue.StatusCode == HttpStatusCode.OK, body);
        Assert.Equal(
            "IssuedExternal",
            JsonSerializer.Deserialize<PurchaseOrderSummaryDto>(body, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Reject_Requires_Reason()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/materials/requests/{SyntheticProcurementFixture.PendingRequestId}/review",
            new MaterialRequestReviewRequest("Reject"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "PROC_VALIDATION_FAILED",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Supervisor_Grn_Sound_Delivery_Then_List_Receipts()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var detail = await client.GetAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}");
        var detailBody = await detail.Content.ReadAsStringAsync();
        Assert.True(detail.StatusCode == HttpStatusCode.OK, detailBody);
        var po = JsonSerializer.Deserialize<PurchaseOrderDetailDto>(detailBody, JsonOptions)!;
        Assert.Single(po.Lines);

        var grn = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/receive-grn",
            new GoodsReceiptRequest(
                "GRN-001",
                new DateOnly(2026, 11, 28),
                "DN-88",
                "WP CAA-1234",
                [
                    new GoodsReceiptLineRequest(
                        po.Lines[0].PurchaseOrderLineId,
                        ArrivedQty: 850m,
                        AcceptedQty: 850m,
                        RejectedQty: 0m,
                        DamagedQty: 0m)
                ]));
        var grnBody = await grn.Content.ReadAsStringAsync();
        Assert.True(grn.StatusCode == HttpStatusCode.OK, grnBody);
        var receipt = JsonSerializer.Deserialize<MaterialReceiptSummaryDto>(grnBody, JsonOptions)!;
        Assert.Equal("SoundCondition", receipt.ConditionStatus);
        Assert.Equal("Submitted", receipt.ReviewStatus);
        Assert.False(receipt.HasQuantityException);
        Assert.Equal(SyntheticFixtureIds.SupervisorUserId, receipt.GateKeeperSupervisorUserId);

        var list = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/materials/receipts");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        Assert.Contains(receipt.ReceiptId.ToString(), listBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Short_Grn_Exception_Then_Pm_Resolve_Keeps_Supervisor_Attestor()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var grn = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/receive-grn",
            new GoodsReceiptRequest(
                "GRN-SHORT-1",
                new DateOnly(2026, 11, 28),
                "DN-89",
                "WP CAA-9999",
                [
                    new GoodsReceiptLineRequest(
                        SyntheticProcurementFixture.IssuedPoLineId,
                        ArrivedQty: 800m,
                        AcceptedQty: 800m,
                        RejectedQty: 0m,
                        DamagedQty: 0m)
                ]));
        var grnBody = await grn.Content.ReadAsStringAsync();
        Assert.True(grn.StatusCode == HttpStatusCode.OK, grnBody);
        var receipt = JsonSerializer.Deserialize<MaterialReceiptSummaryDto>(grnBody, JsonOptions)!;
        Assert.True(receipt.HasQuantityException);
        Assert.Equal("ExceptionPending", receipt.ReviewStatus);
        Assert.Equal("ShortDelivery", receipt.ConditionStatus);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var resolve = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/materials/receipts/{receipt.ReceiptId}/review-exception",
            new GrnExceptionReviewRequest("Accepted short delivery â€” remaining on next truck."));
        var resolveBody = await resolve.Content.ReadAsStringAsync();
        Assert.True(resolve.StatusCode == HttpStatusCode.OK, resolveBody);
        var resolved = JsonSerializer.Deserialize<MaterialReceiptSummaryDto>(resolveBody, JsonOptions)!;
        Assert.Equal("Resolved", resolved.ReviewStatus);
        Assert.Equal(SyntheticFixtureIds.SupervisorUserId, resolved.GateKeeperSupervisorUserId);
        Assert.False(resolved.HasQuantityException);
    }

    [Fact]
    public async Task Pm_Cannot_Attest_Physical_Grn()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/receive-grn",
            new GoodsReceiptRequest(
                "GRN-PM",
                new DateOnly(2026, 11, 28),
                "DN-1",
                "WP-1",
                [
                    new GoodsReceiptLineRequest(
                        SyntheticProcurementFixture.IssuedPoLineId,
                        850m, 850m, 0m, 0m)
                ]));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Contains(
            "PROC_PM_CANNOT_ATTEST_PHYSICAL",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Vendor_List_Has_No_Login_Surface()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync("/v1/contractor/vendors");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var vendors = JsonSerializer.Deserialize<List<ExternalVendorSummaryDto>>(body, JsonOptions);
        Assert.NotNull(vendors);
        Assert.Single(vendors!);
        Assert.Equal(SyntheticProcurementFixture.VendorId, vendors[0].VendorId);
        Assert.DoesNotContain("userId", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("phone", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("email", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Owner_Cannot_Create_Material_Request()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/materials/requests",
            new MaterialRequestCreateRequest(
                SyntheticPlanningFixture.FoundationSlabTaskId,
                "Sand",
                "River sand",
                "m3",
                10m,
                new DateOnly(2026, 12, 1)));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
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
