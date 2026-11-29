using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-4 HTTP: daily-reports role filtering + PM approve/publish + Owner published evidence.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectDailyReportEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task ListDailyReports_AsOwner_ShowsPublishedOnly()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        using var doc = JsonDocument.Parse(body);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
        Assert.Equal(
            SyntheticDailyReportFixture.PublishedReportId,
            doc.RootElement[0].GetProperty("reportId").GetGuid());
        Assert.DoesNotContain("PmInternal", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ObjectKey", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListDailyReports_AsPm_IncludesUnpublished()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var reports = JsonSerializer.Deserialize<List<DailyReportDetailDto>>(body, JsonOptions);
        Assert.NotNull(reports);
        Assert.Equal(3, reports!.Count);
        Assert.Contains(reports, r => r.ReportId == SyntheticDailyReportFixture.SubmittedReportId);
    }

    [Fact]
    public async Task GetByDate_Unpublished_Hidden_From_Owner()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedDate:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Publish_Submitted_Without_Review_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/publish",
            new DailyReportVersionedRequest(1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("FIELD_REVIEWED_NOT_PUBLISHED", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Approve_Then_Publish_Makes_Owner_Visible()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var approve = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/approve",
            new DailyReportVersionedRequest(1));
        var approveBody = await approve.Content.ReadAsStringAsync();
        Assert.True(approve.StatusCode == HttpStatusCode.OK, approveBody);
        var approved = JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(approveBody, JsonOptions)!;
        Assert.Equal("Reviewed", approved.Status);
        Assert.Null(approved.PublishedAt);

        var publish = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/publish",
            new DailyReportVersionedRequest(approved.RowVersion));
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);
        Assert.Equal("Published", JsonSerializer.Deserialize<DailyReportReviewReceiptDto>(publishBody, JsonOptions)!.Status);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var ownerList = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/daily-reports");
        var ownerBody = await ownerList.Content.ReadAsStringAsync();
        Assert.True(ownerList.StatusCode == HttpStatusCode.OK, ownerBody);
        using var doc = JsonDocument.Parse(ownerBody);
        Assert.Equal(2, doc.RootElement.GetArrayLength());
    }

    [Fact]
    public async Task Stale_Approve_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/{SyntheticDailyReportFixture.SubmittedReportId}/approve",
            new DailyReportVersionedRequest(99));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains("FIELD_STALE_REPORT_VERSION", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_Published_Evidence_Hides_Draft_And_ObjectKeys()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/published-evidence");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var evidence = JsonSerializer.Deserialize<List<OwnerPublishedEvidenceDto>>(body, JsonOptions);
        Assert.NotNull(evidence);
        Assert.Single(evidence!);
        Assert.Equal(SyntheticEvidenceFixture.PublishedEvidenceId, evidence[0].EvidenceId);
        Assert.DoesNotContain("objectKey", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private/", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Pm_Cannot_List_Owner_Published_Evidence()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/published-evidence");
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
