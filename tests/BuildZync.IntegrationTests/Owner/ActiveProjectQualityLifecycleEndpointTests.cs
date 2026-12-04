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
/// Batch-3 HTTP: Flag â†’ Assign â†’ Rectify â†’ Publish/Republish â†’ Owner Accept.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "SiteSupervisor")]
public class ActiveProjectQualityLifecycleEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Guid RectifyTaskId =
        Guid.Parse("b4444444-4444-4444-8444-444444444444");

    [Fact]
    public async Task Full_Quality_Lifecycle_Http_Path_Succeeds()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);

        // Owner flags published column task
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var flag = await client.PostAsJsonAsync(FlagPath(), new TaskDefectFlagRequest("Honeycomb"));
        Assert.Equal(HttpStatusCode.OK, flag.StatusCode);

        // PM assigns rectification
        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);
        var assign = await client.PostAsJsonAsync(
            AssignPath(),
            new AssignRectificationRequest(RectifyTaskId));
        var assignBody = await assign.Content.ReadAsStringAsync();
        Assert.True(assign.StatusCode == HttpStatusCode.OK, assignBody);
        Assert.Equal("Rectifying", Deserialize<TaskQualityIssueReceiptDto>(assignBody)!.IssueStatus);

        // Supervisor rectifies (not yet Owner-visible)
        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);
        var rectify = await client.PostAsJsonAsync(
            RectifyPath(),
            new TaskRectificationRequest(Notes: "Patched", EvidenceFileId: Guid.NewGuid()));
        var rectifyBody = await rectify.Content.ReadAsStringAsync();
        Assert.True(rectify.StatusCode == HttpStatusCode.OK, rectifyBody);
        var rectified = Deserialize<TaskQualityIssueReceiptDto>(rectifyBody)!;
        Assert.Equal("Rectified", rectified.DefectEventType);
        Assert.False(rectified.RectificationEvidenceRepublished);

        // Early Owner accept must fail before republish
        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var earlyAccept = await client.PostAsJsonAsync(AcceptPath(), new TaskAcceptRequest());
        Assert.Equal(HttpStatusCode.Conflict, earlyAccept.StatusCode);

        // PM publishes â†’ republish for reinspection
        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);
        var publish = await client.PostAsync(PublishPath(), null);
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);
        Assert.True(Deserialize<TaskQualityIssueReceiptDto>(publishBody)!.RectificationEvidenceRepublished);

        // Owner accepts resolution
        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var accept = await client.PostAsJsonAsync(AcceptPath(), new TaskAcceptRequest(ExpectedRoundNo: 1));
        var acceptBody = await accept.Content.ReadAsStringAsync();
        Assert.True(accept.StatusCode == HttpStatusCode.OK, acceptBody);
        var resolved = Deserialize<TaskQualityIssueReceiptDto>(acceptBody)!;
        Assert.Equal("Resolved", resolved.IssueStatus);
        Assert.True(resolved.OwnerAccepted);
    }

    [Fact]
    public async Task Supervisor_Cannot_Publish()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        await SeedFlaggedAndAssigned(client);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);
        var publish = await client.PostAsync(PublishPath(), null);
        Assert.Equal(HttpStatusCode.Forbidden, publish.StatusCode);
    }

    [Fact]
    public async Task Pm_Cannot_Owner_Accept()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);

        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);
        var accept = await client.PostAsJsonAsync(AcceptPath(), new TaskAcceptRequest());
        Assert.Equal(HttpStatusCode.Forbidden, accept.StatusCode);
    }

    [Fact]
    public async Task Owner_Accept_Unpublished_Without_Issue_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationSlabTaskId}/accept",
            new TaskAcceptRequest());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Owner_Accept_Published_Healthy_Task_Succeeds()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(AcceptPath(), new TaskAcceptRequest());
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        Assert.True(Deserialize<TaskQualityIssueReceiptDto>(body)!.OwnerAccepted);
    }

    private static async Task SeedFlaggedAndAssigned(HttpClient client)
    {
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync(FlagPath(), new TaskDefectFlagRequest("Defect"))).StatusCode);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);
        Assert.Equal(HttpStatusCode.OK,
            (await client.PostAsJsonAsync(AssignPath(), new AssignRectificationRequest(RectifyTaskId))).StatusCode);
    }

    private static string FlagPath() =>
        $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect";

    private static string AssignPath() =>
        $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/assign-rectification";

    private static string RectifyPath() =>
        $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/rectify";

    private static string PublishPath() =>
        $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/publish";

    private static string AcceptPath() =>
        $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/accept";

    private static void AddActor(HttpClient client, Guid userId) =>
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            userId.ToString());

    private static T? Deserialize<T>(string body) =>
        JsonSerializer.Deserialize<T>(body, JsonOptions);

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
