using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-2 HTTP integration: milestone tasks + Owner flag-defect.
/// </summary>
[Trait("Stakeholder", "Owner")]
public class ActiveProjectTaskEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task ListTasks_AsPm_IncludesUnpublished_AndCommercialFields()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var tasks = JsonSerializer.Deserialize<List<PmTaskPlanningDto>>(body, JsonOptions);
        Assert.NotNull(tasks);
        Assert.Equal(2, tasks!.Count);
        Assert.Contains(tasks, t => t.TaskId == SyntheticPlanningFixture.FoundationSlabTaskId && !t.PublishedToOwner);
        Assert.Contains(tasks, t => t.InternalLabourRateMinorUnits is not null);
    }

    [Fact]
    public async Task ListTasks_AsOwner_HidesUnpublished_AndOmitsCommercialFields()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var tasks = JsonSerializer.Deserialize<List<OwnerTaskPlanningDto>>(body, JsonOptions);
        Assert.NotNull(tasks);
        Assert.Single(tasks!);
        Assert.Equal(SyntheticPlanningFixture.FoundationColumnTaskId, tasks[0].TaskId);
        Assert.DoesNotContain("InternalLabourRate", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WageTotal", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ListTasks_UnknownMilestone_Returns404()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones/{Guid.NewGuid()}/tasks");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task FlagDefect_AsOwner_OnPublishedTask_ReturnsFlaggedReceipt()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect",
            new TaskDefectFlagRequest("Honeycomb in column concrete"));

        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var receipt = JsonSerializer.Deserialize<TaskQualityIssueReceiptDto>(body, JsonOptions);
        Assert.NotNull(receipt);
        Assert.Equal("Flagged", receipt!.IssueStatus);
        Assert.Equal(1, receipt.RoundNo);
        Assert.Equal("Honeycomb in column concrete", receipt.LatestIssueNote);
        Assert.Equal("Flagged", receipt.DefectEventType);
        Assert.False(receipt.OwnerAccepted);
    }

    [Fact]
    public async Task FlagDefect_OnUnpublishedTask_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationSlabTaskId}/flag-defect",
            new TaskDefectFlagRequest("Should not flag unpublished"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("QUALITY_TASK_NOT_PUBLISHED", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FlagDefect_AsPm_Returns403()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect",
            new TaskDefectFlagRequest("PM cannot flag"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task FlagDefect_DuplicateOpenIssue_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var path =
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect";

        var first = await client.PostAsJsonAsync(path, new TaskDefectFlagRequest("First flag"));
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        var second = await client.PostAsJsonAsync(path, new TaskDefectFlagRequest("Second flag"));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task FlagDefect_Production_Returns401()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "false");
        });
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect",
            new TaskDefectFlagRequest("Nope"));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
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
