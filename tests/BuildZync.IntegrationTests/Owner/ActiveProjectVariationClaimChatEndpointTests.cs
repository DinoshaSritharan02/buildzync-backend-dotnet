using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Contracts.Modules.DecisionsVariations;
using BuildZync.Contracts.Modules.Finance;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-8 HTTP: variations, claims, and project chat.
/// </summary>
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Shared")]
public class ActiveProjectVariationClaimChatEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Variation_Propose_Then_Owner_Approve()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var submit = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.DraftVariationId}/submit",
            new VariationVersionedRequest(1));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        var proposed = JsonSerializer.Deserialize<VariationSummaryDto>(submitBody, JsonOptions)!;
        Assert.Equal("PendingReview", proposed.Status);
        Assert.Equal(1, proposed.Version);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        // After propose: ProposalVersion=1, RowVersion=2
        var approve = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.DraftVariationId}/approve",
            new VariationVersionedRequest(ExpectedRowVersion: 2, ExpectedProposalVersion: 1));
        var approveBody = await approve.Content.ReadAsStringAsync();
        Assert.True(approve.StatusCode == HttpStatusCode.OK, approveBody);
        Assert.Equal(
            "Approved",
            JsonSerializer.Deserialize<VariationSummaryDto>(approveBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Variation_Reject_Requires_Reason()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/reject",
            new VariationVersionedRequest(2, ExpectedProposalVersion: 1));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "VAR_REJECTION_REASON_REQUIRED",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stale_Variation_Approve_Returns409()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/variations/{SyntheticVariationFixture.PendingReviewVariationId}/approve",
            new VariationVersionedRequest(99, ExpectedProposalVersion: 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Contains(
            "VAR_STALE_VERSION",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_Claim_List_Hides_Draft()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/claims");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var items = JsonSerializer.Deserialize<List<OwnerClaimDecisionDto>>(body, JsonOptions);
        Assert.NotNull(items);
        Assert.Equal(2, items!.Count);
        Assert.Contains(items, i => i.ClaimId == SyntheticClaimFixture.SubmittedClaimId);
        Assert.Contains(items, i => i.ClaimId == SyntheticClaimFixture.ApprovedClaimId);
        Assert.DoesNotContain(items, i => i.Status == "Draft");
        Assert.DoesNotContain("wage", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("margin", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_Claim_With_Line_Submit_Then_Owner_Approve()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var freshMilestoneSource = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa");
        var create = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims",
            new ClaimCreateRequest(
                "CLM-NEW-01",
                "MilestoneStage",
                freshMilestoneSource,
                new ClaimEligibleLineRequest(
                    "Milestone",
                    freshMilestoneSource,
                    "Base",
                    2_000_000_00L,
                    "Fresh milestone stage")));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var created = JsonSerializer.Deserialize<ClaimSummaryDto>(createBody, JsonOptions)!;
        Assert.Equal("Draft", created.Status);

        // After create+line, RowVersion bumped once by AddEligibleLine â†’ 2
        var submit = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/claims/{created.ClaimId}/submit",
            new ClaimVersionedRequest(2));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        Assert.Equal(
            "Submitted",
            JsonSerializer.Deserialize<ClaimSummaryDto>(submitBody, JsonOptions)!.Status);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var decide = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{created.ClaimId}/decision",
            new ClaimVersionedRequest(3, Decision: "Approve"));
        var decideBody = await decide.Content.ReadAsStringAsync();
        Assert.True(decide.StatusCode == HttpStatusCode.OK, decideBody);
        Assert.Equal(
            "Approved",
            JsonSerializer.Deserialize<OwnerClaimDecisionDto>(decideBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Claim_Reject_Requires_Reason()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/claims/{SyntheticClaimFixture.SubmittedClaimId}/decision",
            new ClaimVersionedRequest(2, Decision: "Reject"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "FIN_REJECTION_REASON_REQUIRED",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InApp_Money_Transfer_Denied_Is_Domain_Guarded()
    {
        var denied = BuildZync.Domain.Modules.Finance.ClaimService.RejectInAppMoneyTransfer();
        Assert.False(denied.IsSuccess);
        Assert.Equal(
            BuildZync.Domain.Modules.Finance.FinanceErrorCode.MoneyTransferDenied,
            denied.Error!.Code);
    }

    [Fact]
    public async Task Chat_Owner_Sees_OwnerPm_Thread_Not_Internal()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var threads = JsonSerializer.Deserialize<List<ChatThreadSummaryDto>>(body, JsonOptions);
        Assert.NotNull(threads);
        Assert.Single(threads!);
        Assert.Equal(SyntheticChatFixture.OwnerPmThreadId, threads[0].ThreadId);
        Assert.DoesNotContain(SyntheticChatFixture.InternalThreadId.ToString(), body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Chat_Supervisor_Sees_Internal_Only()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var threads = JsonSerializer.Deserialize<List<ChatThreadSummaryDto>>(body, JsonOptions);
        Assert.NotNull(threads);
        Assert.Single(threads!);
        Assert.Equal(SyntheticChatFixture.InternalThreadId, threads[0].ThreadId);
    }

    [Fact]
    public async Task Chat_Post_Message_Appends_And_Lists_Ordered()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var post = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{SyntheticChatFixture.OwnerPmThreadId}/messages",
            new ChatPostMessageRequest("Please confirm pour window.", "en"));
        var postBody = await post.Content.ReadAsStringAsync();
        Assert.True(post.StatusCode == HttpStatusCode.OK, postBody);
        var message = JsonSerializer.Deserialize<ChatMessageSummaryDto>(postBody, JsonOptions)!;
        Assert.Equal(2, message.SequenceNo);
        Assert.Equal(1, message.RevisionNo);

        var list = await client.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{SyntheticChatFixture.OwnerPmThreadId}/messages");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        var messages = JsonSerializer.Deserialize<List<ChatMessageSummaryDto>>(listBody, JsonOptions)!;
        Assert.Equal(2, messages.Count);
        Assert.Equal(1, messages[0].SequenceNo);
        Assert.Equal(2, messages[1].SequenceNo);
    }

    [Fact]
    public async Task Supervisor_Cannot_Post_On_OwnerPm_Thread()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{SyntheticChatFixture.OwnerPmThreadId}/messages",
            new ChatPostMessageRequest("Should not work"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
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
