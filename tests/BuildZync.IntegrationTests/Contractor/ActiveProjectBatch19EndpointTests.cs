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

/// <summary>Batch-19 HTTP: PO transition â†’ close/fulfill.</summary>
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectBatch19EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Purchase_Order_Transition_Delivered_Then_Close_Fulfills_Mr()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var deliver = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/transition",
            new PurchaseOrderTransitionRequest("Delivered", ExpectedRowVersion: 1));
        var deliverBody = await deliver.Content.ReadAsStringAsync();
        Assert.True(deliver.StatusCode == HttpStatusCode.OK, deliverBody);
        var delivered = JsonSerializer.Deserialize<PurchaseOrderSummaryDto>(deliverBody, JsonOptions)!;
        Assert.Equal("Delivered", delivered.Status);
        Assert.Equal(2, delivered.RowVersion);

        var close = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/purchase-orders/{SyntheticProcurementFixture.IssuedPoId}/close",
            new PurchaseOrderCloseRequest(ExpectedRowVersion: 2));
        var closeBody = await close.Content.ReadAsStringAsync();
        Assert.True(close.StatusCode == HttpStatusCode.OK, closeBody);
        Assert.Equal(
            "Closed",
            JsonSerializer.Deserialize<PurchaseOrderSummaryDto>(closeBody, JsonOptions)!.Status);

        var requests = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/materials/requests");
        var requestsBody = await requests.Content.ReadAsStringAsync();
        Assert.True(requests.StatusCode == HttpStatusCode.OK, requestsBody);
        var list = JsonSerializer.Deserialize<List<MaterialRequestSummaryDto>>(requestsBody, JsonOptions)!;
        Assert.Contains(
            list,
            r => r.MaterialRequestId == SyntheticProcurementFixture.OrderedRequestId
                 && r.Status == "Fulfilled");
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
