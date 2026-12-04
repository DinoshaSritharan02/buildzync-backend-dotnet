using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Documents;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-5 HTTP: document register/list/publish/ack + daily-report return.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectDocumentEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task ListDocuments_AsOwner_ShowsPublishedOnly_WithoutObjectKeys()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/documents");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var docs = JsonSerializer.Deserialize<List<OwnerPublishedDocumentDto>>(body, JsonOptions);
        Assert.NotNull(docs);
        Assert.Single(docs!);
        Assert.Equal(SyntheticDocumentFixture.PublishedDocumentId, docs[0].DocumentId);
        Assert.DoesNotContain("objectKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("org/proj", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListDocuments_AsPm_IncludesInternal()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/documents");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var docs = JsonSerializer.Deserialize<List<DocumentSummaryDto>>(body, JsonOptions);
        Assert.NotNull(docs);
        // Internal + Published + MunicipalPermit (compliance seed; still PM-visible Internal).
        Assert.Equal(3, docs!.Count);
        Assert.Contains(docs, d => d.DocumentId == SyntheticDocumentFixture.InternalDocumentId);
        Assert.Contains(docs, d => d.DocumentId == SyntheticDocumentFixture.PublishedDocumentId);
        Assert.Contains(docs, d => d.DocumentId == SyntheticDocumentFixture.MunicipalPermitDocumentId);
    }

    [Fact]
    public async Task Register_Then_Publish_Makes_Owner_Visible()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var register = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents",
            new DocumentRegisterRequest(
                "Roof Framing",
                "DRW-ROOF-01",
                "ArchitecturalDrawing",
                "Rev-01",
                "org/proj/docs/roof-rev-01.pdf",
                "application/pdf",
                8000,
                RequiresOwnerAcknowledgement: false));

        var registerBody = await register.Content.ReadAsStringAsync();
        Assert.True(register.StatusCode == HttpStatusCode.OK, registerBody);
        var receipt = JsonSerializer.Deserialize<DocumentMutationReceiptDto>(registerBody, JsonOptions)!;
        Assert.Equal("Internal", receipt.OwnerPublicationStatus);

        var publish = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents/{receipt.DocumentId}/publish",
            null);
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);
        Assert.Equal("Published",
            JsonSerializer.Deserialize<DocumentMutationReceiptDto>(publishBody, JsonOptions)!.OwnerPublicationStatus);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var ownerList = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/documents");
        var ownerBody = await ownerList.Content.ReadAsStringAsync();
        Assert.True(ownerList.StatusCode == HttpStatusCode.OK, ownerBody);
        using var doc = JsonDocument.Parse(ownerBody);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Register_With_Public_Url_ObjectKey_Is_Rejected()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents",
            new DocumentRegisterRequest(
                "Bad",
                "DRW-BAD",
                "ArchitecturalDrawing",
                "Rev-01",
                "https://cdn.example/public.pdf",
                "application/pdf",
                1000,
                false));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("DOC_PUBLIC_URL_FORBIDDEN", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_Acknowledge_Published_Document_Succeeds()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/documents/{SyntheticDocumentFixture.PublishedDocumentId}/acknowledge",
            null);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        Assert.NotNull(JsonSerializer.Deserialize<DocumentMutationReceiptDto>(body, JsonOptions)!.AcknowledgedAt);
    }

    [Fact]
    public async Task Supervisor_Cannot_Register_Documents()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/documents",
            new DocumentRegisterRequest(
                "Nope",
                "DRW-X",
                "ArchitecturalDrawing",
                "Rev-01",
                "org/proj/docs/x.pdf",
                "application/pdf",
                1000,
                false));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Return_DailyReport_Requires_Reason_And_Succeeds()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var missingReason = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/return",
            new DailyReportReturnRequest(1, "  "));
        Assert.Equal(HttpStatusCode.BadRequest, missingReason.StatusCode);

        var returned = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/return",
            new DailyReportReturnRequest(1, "Incomplete labour count"));
        var body = await returned.Content.ReadAsStringAsync();
        Assert.True(returned.StatusCode == HttpStatusCode.OK, body);
        Assert.Equal("Returned",
            JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(body, JsonOptions)!.Status);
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
