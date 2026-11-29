using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-27 HTTP: admin project detail, compliance docs, document void/return.
/// </summary>
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectBatch27EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Admin_Project_Detail_And_Compliance_Docs()
    {
        await using var factory = CreateFixtureHost();
        using var admin = CreateClient(factory);
        AddActor(admin, SyntheticFixtureIds.AdminUserId);

        var project = await admin.GetAsync($"/v1/admin/projects/{SyntheticFixtureIds.ProjectId}");
        var projectBody = await project.Content.ReadAsStringAsync();
        Assert.True(project.StatusCode == HttpStatusCode.OK, projectBody);
        Assert.Equal(
            SyntheticFixtureIds.ProjectId,
            JsonSerializer.Deserialize<AdminProjectRegistryItemDto>(projectBody, JsonOptions)!.ProjectId);
        Assert.DoesNotContain("claim", projectBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("bank", projectBody, StringComparison.OrdinalIgnoreCase);

        var docs = await admin.GetAsync(
            $"/v1/admin/projects/{SyntheticFixtureIds.ProjectId}/compliance-docs");
        var docsBody = await docs.Content.ReadAsStringAsync();
        Assert.True(docs.StatusCode == HttpStatusCode.OK, docsBody);
        var rows = JsonSerializer.Deserialize<List<AdminComplianceDocumentDto>>(docsBody, JsonOptions);
        Assert.NotNull(rows);
        Assert.Contains(rows!, d => d.DocumentId == SyntheticDocumentFixture.MunicipalPermitDocumentId);
        Assert.DoesNotContain("objectKey", docsBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Document_Return_Then_Void()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var tech = await pm.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}/tech-review",
            null);
        Assert.True(tech.StatusCode == HttpStatusCode.OK, await tech.Content.ReadAsStringAsync());

        var returned = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}/return",
            new DocumentReturnRequest("Missing stamp on drawing"));
        var returnedBody = await returned.Content.ReadAsStringAsync();
        Assert.True(returned.StatusCode == HttpStatusCode.OK, returnedBody);
        Assert.Equal(
            "Returned",
            JsonSerializer.Deserialize<DocumentMutationReceiptDto>(returnedBody, JsonOptions)!.ReviewState);

        var voided = await pm.DeleteAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.InternalDocumentId}");
        var voidedBody = await voided.Content.ReadAsStringAsync();
        Assert.True(voided.StatusCode == HttpStatusCode.OK, voidedBody);
        Assert.Contains("Withdrawn", voidedBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("objectKey", voidedBody, StringComparison.OrdinalIgnoreCase);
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
