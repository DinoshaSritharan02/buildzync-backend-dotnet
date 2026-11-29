using System.Net;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// HTTP integration tests for the first Dev2 Active Project read endpoints.
/// Uses Testing + synthetic fixtures (not live Auth/DB).
/// </summary>
[Trait("Stakeholder", "Shared")]
public class ActiveProjectReadEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    [Fact]
    public async Task GetSnapshot_AsOwner_Returns200_WithMilestones()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.OwnerUserId.ToString());

        var response = await client.GetAsync($"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected OK, got {(int)response.StatusCode}: {body}");

        var snapshot = Deserialize<ActiveProjectSnapshotDto>(body);
        Assert.NotNull(snapshot);
        Assert.Equal(SyntheticFixtureIds.ProjectId, snapshot!.ProjectId);
        Assert.Equal(2, snapshot.Milestones.Count);
        Assert.NotNull(snapshot.ContractValue);
    }

    [Fact]
    public async Task GetMilestones_AsPm_Returns200_RegisterAlignedPath()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.ContractorPmUserId.ToString());

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected OK, got {(int)response.StatusCode}: {body}");

        var milestones = Deserialize<List<ActiveMilestoneSummaryDto>>(body);
        Assert.NotNull(milestones);
        Assert.Equal(2, milestones!.Count);
        Assert.Contains(milestones, m => m.MilestoneId == SyntheticFixtureIds.FoundationMilestoneId);
    }

    [Fact]
    public async Task GetSnapshot_AsSupervisor_RedactsContractValue()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.SupervisorUserId.ToString());

        var response = await client.GetAsync($"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Expected OK, got {(int)response.StatusCode}: {body}");

        var snapshot = Deserialize<ActiveProjectSnapshotDto>(body);
        Assert.NotNull(snapshot);
        Assert.Null(snapshot!.ContractValue);
    }

    [Fact]
    public async Task GetSnapshot_WrongProject_Returns404()
    {
        await using var factory = CreateFixtureHost();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.OwnerUserId.ToString());

        var unknownProject = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
        var response = await client.GetAsync($"/v1/active/projects/{unknownProject}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetSnapshot_UnassignedSupervisor_Returns404()
    {
        await using var factory = CreateFixtureHost();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.UnassignedSupervisorUserId.ToString());

        var response = await client.GetAsync($"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetSnapshot_MissingSyntheticHeader_Returns401()
    {
        await using var factory = CreateFixtureHost();
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetMilestones_WithoutFixtures_Returns401()
    {
        await using var factory = CreateHost(enableSyntheticFixtures: false);
        using var client = factory.CreateClient();

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetSnapshot_Production_Returns401_EvenWithSyntheticHeader()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
        });
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.OwnerUserId.ToString());

        var response = await client.GetAsync($"/v1/active/projects/{SyntheticFixtureIds.ProjectId}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Planning_Summary_Route_Returns200_ForAuthorizedActor()
    {
        await using var factory = CreateFixtureHost();
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            SyntheticFixtureIds.OwnerUserId.ToString());

        var response = await client.GetAsync(
            $"/v1/active/projects/{SyntheticFixtureIds.ProjectId}/planning");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static WebApplicationFactory<Program> CreateFixtureHost() =>
        CreateHost(enableSyntheticFixtures: true);

    private static WebApplicationFactory<Program> CreateHost(bool enableSyntheticFixtures) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(
                SyntheticFixtureEnvironment.EnableConfigKey,
                enableSyntheticFixtures ? "true" : "false");
        });

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static T? Deserialize<T>(string body) =>
        System.Text.Json.JsonSerializer.Deserialize<T>(
            body,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
}
