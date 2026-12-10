using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Modules.HandoverReviews;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-22 HTTP: complete-readiness, quality bind/evidence, task + milestone execution reads.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Shared")]
public class ActiveProjectBatch22EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Complete_Readiness_Reports_Blocking_Gate_Codes()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var response = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/complete-readiness");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var dto = JsonSerializer.Deserialize<ProjectCompleteReadinessDto>(body, JsonOptions)!;
        Assert.False(dto.Ready);
        Assert.False(dto.MilestonesAccepted);
        Assert.Contains(HandoverErrorCode.MilestonesNotAccepted, dto.BlockingCodes);
        Assert.Contains(HandoverErrorCode.FinanceNotCleared, dto.BlockingCodes);
    }

    [Fact]
    public async Task Flag_Missing_Task_Uses_Bind_Semantics()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var missingTaskId = Guid.Parse("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
        var response = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{missingTaskId}/flag-defect",
            new TaskDefectFlagRequest("ghost task defect"));
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("QUALITY_TASK_NOT_FOUND", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_Quality_Issue_And_Link_Owner_Inspection_Evidence()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var get = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/quality-issue");
        var getBody = await get.Content.ReadAsStringAsync();
        Assert.True(get.StatusCode == HttpStatusCode.OK, getBody);
        Assert.Equal(
            "None",
            JsonSerializer.Deserialize<TaskQualityIssueReceiptDto>(getBody, JsonOptions)!.IssueStatus);

        var link = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/quality/evidence/owner-inspection",
            new QualityEvidenceLinkRequest(SyntheticEvidenceFixture.PublishedEvidenceId));
        var linkBody = await link.Content.ReadAsStringAsync();
        Assert.True(link.StatusCode == HttpStatusCode.OK, linkBody);
        var reference = JsonSerializer.Deserialize<QualityIssueEvidenceReferenceDto>(linkBody, JsonOptions)!;
        Assert.Equal(SyntheticEvidenceFixture.PublishedEvidenceId, reference.EvidenceId);
        Assert.Equal("owner-inspection", reference.LinkPurpose);
        Assert.DoesNotContain("ObjectKey", linkBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private/", linkBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Link_Draft_Evidence_For_Owner_Inspection_Is_Rejected()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var link = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationSlabTaskId}/quality/evidence/owner-inspection",
            new QualityEvidenceLinkRequest(SyntheticEvidenceFixture.DraftEvidenceId));
        var body = await link.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Conflict, link.StatusCode);
        Assert.Contains("QUALITY_UNPUBLISHED_EVIDENCE_DENIED", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_Milestone_Task_And_Execution()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var task = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}");
        var taskBody = await task.Content.ReadAsStringAsync();
        Assert.True(task.StatusCode == HttpStatusCode.OK, taskBody);
        Assert.True(
            JsonSerializer.Deserialize<PmTaskPlanningDto>(taskBody, JsonOptions)!.PublishedToOwner);

        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);
        var unpublished = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationSlabTaskId}");
        Assert.Equal(HttpStatusCode.NotFound, unpublished.StatusCode);

        var execution = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/execution");
        var executionBody = await execution.Content.ReadAsStringAsync();
        Assert.True(execution.StatusCode == HttpStatusCode.OK, executionBody);
        Assert.Equal(
            SyntheticFixtureIds.FoundationMilestoneId,
            JsonSerializer.Deserialize<MilestoneExecutionDto>(executionBody, JsonOptions)!.MilestoneId);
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
