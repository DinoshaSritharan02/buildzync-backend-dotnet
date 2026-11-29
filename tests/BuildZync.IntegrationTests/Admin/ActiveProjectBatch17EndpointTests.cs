using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-17 harden: announcement configure/validate, audit category filter,
/// Supervisor commercial redaction regression, unassigned 403.
/// </summary>
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "SiteSupervisor")]
public class ActiveProjectBatch17EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Announcement_Configure_Then_Validate_Before_Publish()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.AdminUserId);

        var create = await client.PostAsJsonAsync(
            "/v1/admin/announcements",
            new AdminAnnouncementCreateRequest(
                "Draft bulletin",
                "Initial body",
                "AllEligibleUsers"));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var draft = JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(createBody, JsonOptions)!;

        var configure = await client.PostAsJsonAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/configure",
            new AdminAnnouncementConfigureRequest(
                Title: "Configured bulletin",
                Body: "Updated PPE reminder",
                Audience: "ContractorsOnly"));
        var configureBody = await configure.Content.ReadAsStringAsync();
        Assert.True(configure.StatusCode == HttpStatusCode.OK, configureBody);
        var configured = JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(configureBody, JsonOptions)!;
        Assert.Equal("Draft", configured.Status);
        Assert.Equal("Configured bulletin", configured.Title);
        Assert.True(configured.PayloadVersion > draft.PayloadVersion);

        var validate = await client.PostAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/validate",
            null);
        var validateBody = await validate.Content.ReadAsStringAsync();
        Assert.True(validate.StatusCode == HttpStatusCode.OK, validateBody);
        Assert.Equal(
            "Validated",
            JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(validateBody, JsonOptions)!.Status);

        var publish = await client.PostAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/publish",
            null);
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);
        Assert.True(
            JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(publishBody, JsonOptions)!
                .IsPayloadImmutable);

        var audit = await client.GetAsync(
            $"/v1/admin/audit?subjectId={draft.AnnouncementId}&category=AnnouncementConfigure");
        var auditBody = await audit.Content.ReadAsStringAsync();
        Assert.True(audit.StatusCode == HttpStatusCode.OK, auditBody);
        var events = JsonSerializer.Deserialize<List<AdminAnnouncementAuditViewDto>>(auditBody, JsonOptions)!;
        Assert.NotEmpty(events);
        Assert.All(events, e => Assert.Equal("AnnouncementConfigure", e.Category));
    }

    [Fact]
    public async Task Unassigned_Supervisor_Cannot_Read_Project_Snapshot()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.UnassignedSupervisorUserId);

        var response = await client.GetAsync(
            $"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Assigned_Supervisor_Snapshot_Redacts_ContractValue()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.GetAsync(
            $"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var snapshot = JsonSerializer.Deserialize<ActiveProjectSnapshotDto>(body, JsonOptions)!;
        Assert.Null(snapshot.ContractValue);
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
