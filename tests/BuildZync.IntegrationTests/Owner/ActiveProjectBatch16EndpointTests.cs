using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-16 HTTP: media upload retry, quality outbox fan-out,
/// variation baseline apply, open-issue blocks milestone accept.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectBatch16EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly Guid AgreementId =
        Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Media_Retry_Upload_Intent_Increments_Attempt()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var create = await client.PostAsJsonAsync(
            $"/v1/files/upload-sessions?projectId={SyntheticFixtureIds.ProjectId}",
            new MediaUploadSessionRequest(
                SyntheticPlanningFixture.FoundationSlabTaskId,
                "image/png",
                50_000));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var session = JsonSerializer.Deserialize<MediaUploadSessionDto>(createBody, JsonOptions)!;
        Assert.Equal(1, session.AttemptCount);

        var retry = await client.PostAsync(
            $"/v1/files/upload-sessions/{session.IntentId}/retry",
            null);
        var retryBody = await retry.Content.ReadAsStringAsync();
        Assert.True(retry.StatusCode == HttpStatusCode.OK, retryBody);
        var retried = JsonSerializer.Deserialize<MediaUploadSessionDto>(retryBody, JsonOptions)!;
        Assert.Equal("Pending", retried.Status);
        Assert.Equal(2, retried.AttemptCount);
    }

    [Fact]
    public async Task Quality_Flag_Enqueues_Notification_Outbox()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var flag = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect",
            new TaskDefectFlagRequest("Honeycomb visible"));
        var flagBody = await flag.Content.ReadAsStringAsync();
        Assert.True(flag.StatusCode == HttpStatusCode.OK, flagBody);

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);
        var outbox = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox");
        var outboxBody = await outbox.Content.ReadAsStringAsync();
        Assert.True(outbox.StatusCode == HttpStatusCode.OK, outboxBody);
        var entries = JsonSerializer.Deserialize<List<NotificationOutboxEntryDto>>(outboxBody, JsonOptions)!;
        // Fan-out correlates thread to task id; actor (Owner) is excluded from recipients.
        var forTask = entries
            .Where(e => e.ThreadId == SyntheticPlanningFixture.FoundationColumnTaskId)
            .ToList();
        Assert.NotEmpty(forTask);
        Assert.Contains(forTask, e => e.RecipientUserId == SyntheticFixtureIds.ContractorPmUserId);
        Assert.Contains(forTask, e => e.RecipientUserId == SyntheticFixtureIds.SupervisorUserId);
        Assert.DoesNotContain(forTask, e => e.RecipientUserId == SyntheticFixtureIds.OwnerUserId);
    }

    [Fact]
    public async Task Variation_Apply_Baseline_Once_After_Owner_Approve()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var approve = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/approve",
            new VariationVersionedRequest(2, ExpectedProposalVersion: 1));
        var approveBody = await approve.Content.ReadAsStringAsync();
        Assert.True(approve.StatusCode == HttpStatusCode.OK, approveBody);
        var approved = JsonSerializer.Deserialize<VariationSummaryDto>(approveBody, JsonOptions)!;

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        // Approved variation row version advanced on approve (seed was 2 â†’ 3).
        var apply = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/apply-baseline",
            new VariationBaselineApplyRequest(AgreementId, ExpectedRowVersion: 3));
        var applyBody = await apply.Content.ReadAsStringAsync();
        Assert.True(apply.StatusCode == HttpStatusCode.OK, applyBody);
        var receipt = JsonSerializer.Deserialize<VariationBaselineApplyReceiptDto>(applyBody, JsonOptions)!;
        Assert.Equal("AppliedToBaseline", receipt.Status);
        Assert.Equal("120000000", approved.AssessedCostImpact!.AmountMinorUnits);
        Assert.Equal("4620000000", receipt.NewContractValue.AmountMinorUnits);

        var again = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/apply-baseline",
            new VariationBaselineApplyRequest(AgreementId, ExpectedRowVersion: receipt.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Contains(
            "VAR_DUPLICATE_BASELINE_POST",
            await again.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Open_Quality_Issue_Blocks_Milestone_Accept()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var flag = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/flag-defect",
            new TaskDefectFlagRequest("Open defect blocks sign-off"));
        Assert.Equal(HttpStatusCode.OK, flag.StatusCode);

        var accept = await owner.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/accept",
            new MilestoneAcceptRequest(1));
        var acceptBody = await accept.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.Conflict, accept.StatusCode);
        Assert.Contains(
            "QUALITY_CLOSE_REQUIRES_OWNER",
            acceptBody,
            StringComparison.Ordinal);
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
