using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.Abstractions;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Contracts.Modules.HandoverReviews;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Finance;
using BuildZync.Domain.Modules.PlanningQuality.Execution;
using BuildZync.Domain.Modules.PlanningQuality.Quality;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-13 HTTP: project COMPLETE (M8-04), notification outbox (M6-16),
/// Admin org suspend (M7-03), forecast snapshots (M4-08).
/// </summary>
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "Owner")]
public class ActiveProjectBatch13EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Complete_Project_After_Owner_Accepted_Handover()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        // Premature completion blocked when milestones/issues/claims are still open
        var blockedResp = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/complete",
            new ProjectCompleteRequest(SyntheticHandoverFixture.AcceptedHandoverId));
        Assert.Equal(HttpStatusCode.Conflict, blockedResp.StatusCode);

        // Satisfy real milestone, quality issue, and finance gates in synthetic workspaces
        using (var scope = factory.Services.CreateScope())
        {
            var msWs = scope.ServiceProvider.GetRequiredService<IMilestoneExecutionWorkspace>();
            foreach (var msId in new[] { SyntheticFixtureIds.FoundationMilestoneId, SyntheticFixtureIds.SuperstructureMilestoneId })
            {
                var st = await msWs.GetAsync(SyntheticFixtureIds.ProjectId, msId);
                if (st is not null)
                    msWs.Save(st with { Status = MilestoneStatus.CompletedAccepted });
            }

            var issueWs = scope.ServiceProvider.GetRequiredService<ITaskQualityIssueWorkspace>();
            foreach (var issue in issueWs.ListForProject(SyntheticFixtureIds.ProjectId))
            {
                issueWs.Save(issue with { IssueStatus = OwnerIssueStatus.Resolved });
            }

            var claimWs = scope.ServiceProvider.GetRequiredService<IClaimWorkspace>();
            var actor = new ActorContext(SyntheticFixtureIds.ContractorPmUserId, ActorRole.ContractorPm, SyntheticFixtureIds.OrganisationId, [SyntheticFixtureIds.ProjectId], false);
            foreach (var claim in await claimWs.ListAsync(SyntheticFixtureIds.ProjectId, actor))
            {
                claimWs.Save(claim with { Status = ClaimStatus.Reconciled });
            }
        }

        var response = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/complete",
            new ProjectCompleteRequest(SyntheticHandoverFixture.AcceptedHandoverId));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var dto = JsonSerializer.Deserialize<ProjectCompletionSummaryDto>(body, JsonOptions)!;
        Assert.Equal("Completed", dto.LifecycleStatus);
        Assert.Equal(SyntheticHandoverFixture.AcceptedHandoverId, dto.HandoverId);

        var again = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/complete",
            new ProjectCompleteRequest(SyntheticHandoverFixture.AcceptedHandoverId));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains(
            "HND_FINAL_REVISION_IMMUTABLE",
            await again.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Premature_Complete_On_Submitted_Handover_Is_Rejected()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/complete",
            new ProjectCompleteRequest(SyntheticHandoverFixture.SubmittedHandoverId));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            "HND_PREMATURE_COMPLETE",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Notification_Outbox_List_And_Idempotent_Retry()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var list = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        Assert.Contains(
            SyntheticChatFixture.SeedOutboxEntryId.ToString(),
            listBody,
            StringComparison.OrdinalIgnoreCase);

        var retry = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox/{SyntheticChatFixture.SeedOutboxEntryId}/retry",
            new NotificationOutboxRetryRequest(DeliverySucceeded: true));
        var retryBody = await retry.Content.ReadAsStringAsync();
        Assert.True(retry.StatusCode == HttpStatusCode.OK, retryBody);
        Assert.Equal(
            "Delivered",
            JsonSerializer.Deserialize<NotificationOutboxEntryDto>(retryBody, JsonOptions)!.Status);

        var again = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox/{SyntheticChatFixture.SeedOutboxEntryId}/retry",
            new NotificationOutboxRetryRequest(DeliverySucceeded: true));
        var againBody = await again.Content.ReadAsStringAsync();
        Assert.True(again.StatusCode == HttpStatusCode.OK, againBody);
        Assert.Equal(
            "Delivered",
            JsonSerializer.Deserialize<NotificationOutboxEntryDto>(againBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Admin_Suspend_And_Reactivate_Organisation()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.AdminUserId);

        var list = await client.GetAsync("/v1/admin/organisations");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var suspend = await client.PostAsJsonAsync(
            $"/v1/admin/organisations/{SyntheticFixtureIds.OrganisationId}/suspend",
            new AdminAccountRestrictionRequest("Compliance hold", 1));
        var suspendBody = await suspend.Content.ReadAsStringAsync();
        Assert.True(suspend.StatusCode == HttpStatusCode.OK, suspendBody);
        Assert.Equal(
            "Suspended",
            JsonSerializer.Deserialize<AdminOrganisationDirectoryItemDto>(suspendBody, JsonOptions)!
                .AccountStatus);

        var reactivate = await client.PostAsJsonAsync(
            $"/v1/admin/organisations/{SyntheticFixtureIds.OrganisationId}/reactivate",
            new AdminAccountRestrictionRequest("Hold cleared", 2));
        var reactivateBody = await reactivate.Content.ReadAsStringAsync();
        Assert.True(reactivate.StatusCode == HttpStatusCode.OK, reactivateBody);
        Assert.Equal(
            "Active",
            JsonSerializer.Deserialize<AdminOrganisationDirectoryItemDto>(reactivateBody, JsonOptions)!
                .AccountStatus);
    }

    [Fact]
    public async Task Forecast_Baseline_Then_Revision_Without_Ai_Payload()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var baseline = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/forecast-snapshots/baseline",
            new ForecastBaselineCreateRequest("batch-13-baseline"));
        var baselineBody = await baseline.Content.ReadAsStringAsync();
        Assert.True(baseline.StatusCode == HttpStatusCode.OK, baselineBody);
        var snap = JsonSerializer.Deserialize<ForecastSnapshotDto>(baselineBody, JsonOptions)!;
        Assert.True(snap.IsBaseline);
        Assert.True(snap.TaskCount >= 1);
        Assert.DoesNotContain("prediction", baselineBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("aiModel", baselineBody, StringComparison.OrdinalIgnoreCase);

        var revision = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/forecast-snapshots/revisions",
            new ForecastRevisionCreateRequest(snap.SnapshotId, ExpectedNextRevisionNumber: 2));
        var revisionBody = await revision.Content.ReadAsStringAsync();
        Assert.True(revision.StatusCode == HttpStatusCode.OK, revisionBody);
        Assert.Equal(
            2,
            JsonSerializer.Deserialize<ForecastSnapshotDto>(revisionBody, JsonOptions)!.RevisionNumber);

        var list = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/forecast-snapshots");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var doc = JsonDocument.Parse(await list.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetArrayLength() >= 2);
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
