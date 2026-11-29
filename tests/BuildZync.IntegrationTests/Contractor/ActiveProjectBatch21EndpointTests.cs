using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Contracts.Modules.Procurement;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-21 HTTP: detail GETs for documents, variations, handover, claims,
/// material requests, PO, receipts, and forecast snapshots.
/// </summary>
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "SiteSupervisor")]
public class ActiveProjectBatch21EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Get_Document_AsPm_And_Owner_PublishedOnly_Without_ObjectKey()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var internalGet = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}");
        var internalBody = await internalGet.Content.ReadAsStringAsync();
        Assert.True(internalGet.StatusCode == HttpStatusCode.OK, internalBody);
        Assert.DoesNotContain("ObjectKey", internalBody, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(
            SyntheticDocumentFixture.InternalDocumentId,
            JsonSerializer.Deserialize<DocumentSummaryDto>(internalBody, JsonOptions)!.DocumentId);

        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var ownerInternal = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}");
        Assert.Equal(HttpStatusCode.NotFound, ownerInternal.StatusCode);

        var ownerPublished = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.PublishedDocumentId}");
        var publishedBody = await ownerPublished.Content.ReadAsStringAsync();
        Assert.True(ownerPublished.StatusCode == HttpStatusCode.OK, publishedBody);
        Assert.DoesNotContain("ObjectKey", publishedBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("objectKey", publishedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_Variation_And_Handover_Detail()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var variation = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.DraftVariationId}");
        var variationBody = await variation.Content.ReadAsStringAsync();
        Assert.True(variation.StatusCode == HttpStatusCode.OK, variationBody);
        Assert.Equal(
            SyntheticVariationFixture.DraftVariationId,
            JsonSerializer.Deserialize<VariationSummaryDto>(variationBody, JsonOptions)!.VariationId);

        var handover = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/handover/{SyntheticHandoverFixture.DraftHandoverId}");
        var handoverBody = await handover.Content.ReadAsStringAsync();
        Assert.True(handover.StatusCode == HttpStatusCode.OK, handoverBody);
        Assert.Equal(
            SyntheticHandoverFixture.DraftHandoverId,
            JsonSerializer.Deserialize<HandoverPackageSummaryDto>(handoverBody, JsonOptions)!.HandoverId);

        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var ownerDraft = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/handover/{SyntheticHandoverFixture.DraftHandoverId}");
        Assert.Equal(HttpStatusCode.NotFound, ownerDraft.StatusCode);

        var ownerSubmitted = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/handover/{SyntheticHandoverFixture.SubmittedHandoverId}");
        var submittedBody = await ownerSubmitted.Content.ReadAsStringAsync();
        Assert.True(ownerSubmitted.StatusCode == HttpStatusCode.OK, submittedBody);
        Assert.DoesNotContain("ObjectKey", submittedBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Get_Contractor_Claim_Draft_Visible_To_Pm()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var response = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.DraftClaimId}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var dto = JsonSerializer.Deserialize<ClaimSummaryDto>(body, JsonOptions)!;
        Assert.Equal(SyntheticClaimFixture.DraftClaimId, dto.ClaimId);
        Assert.Equal("Draft", dto.Status);
    }

    [Fact]
    public async Task Get_Material_Request_Po_And_Receipt()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var mr = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/materials/requests/{SyntheticProcurementFixture.PendingRequestId}");
        var mrBody = await mr.Content.ReadAsStringAsync();
        Assert.True(mr.StatusCode == HttpStatusCode.OK, mrBody);
        Assert.Equal(
            "PendingPM",
            JsonSerializer.Deserialize<MaterialRequestSummaryDto>(mrBody, JsonOptions)!.Status);

        var po = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}");
        var poBody = await po.Content.ReadAsStringAsync();
        Assert.True(po.StatusCode == HttpStatusCode.OK, poBody);
        var poDto = JsonSerializer.Deserialize<PurchaseOrderSummaryDto>(poBody, JsonOptions)!;
        Assert.Equal(SyntheticProcurementFixture.IssuedPoId, poDto.PurchaseOrderId);
        Assert.Equal(SyntheticProcurementFixture.OrderedRequestId, poDto.MaterialRequestId);

        using var supervisor = CreateClient(factory);
        AddActor(supervisor, SyntheticFixtureIds.SupervisorUserId);

        var receive = await supervisor.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/receive-grn",
            new GoodsReceiptRequest(
                "GRN-B21-001",
                new DateOnly(2026, 11, 25),
                "DN-B21",
                "WP B21-001",
                [
                    new GoodsReceiptLineRequest(
                        SyntheticProcurementFixture.IssuedPoLineId,
                        ArrivedQty: 850m,
                        AcceptedQty: 850m,
                        RejectedQty: 0m,
                        DamagedQty: 0m)
                ]));
        var receiveBody = await receive.Content.ReadAsStringAsync();
        Assert.True(receive.StatusCode == HttpStatusCode.OK, receiveBody);
        var receipt = JsonSerializer.Deserialize<MaterialReceiptSummaryDto>(receiveBody, JsonOptions)!;

        var getReceipt = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/materials/receipts/{receipt.ReceiptId}");
        var getReceiptBody = await getReceipt.Content.ReadAsStringAsync();
        Assert.True(getReceipt.StatusCode == HttpStatusCode.OK, getReceiptBody);
        Assert.Equal(
            receipt.ReceiptId,
            JsonSerializer.Deserialize<MaterialReceiptSummaryDto>(getReceiptBody, JsonOptions)!.ReceiptId);
    }

    [Fact]
    public async Task Get_Forecast_Snapshot_Without_Ai_Payload()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var baseline = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/forecast-snapshots/baseline",
            new ForecastBaselineCreateRequest("batch-21-baseline"));
        var baselineBody = await baseline.Content.ReadAsStringAsync();
        Assert.True(baseline.StatusCode == HttpStatusCode.OK, baselineBody);
        var snap = JsonSerializer.Deserialize<ForecastSnapshotDto>(baselineBody, JsonOptions)!;

        var get = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/forecast-snapshots/{snap.SnapshotId}");
        var getBody = await get.Content.ReadAsStringAsync();
        Assert.True(get.StatusCode == HttpStatusCode.OK, getBody);
        Assert.Equal(
            snap.SnapshotId,
            JsonSerializer.Deserialize<ForecastSnapshotDto>(getBody, JsonOptions)!.SnapshotId);
        Assert.DoesNotContain("prediction", getBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("aiModel", getBody, StringComparison.OrdinalIgnoreCase);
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
