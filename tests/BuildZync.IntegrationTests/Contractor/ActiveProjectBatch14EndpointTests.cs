using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-14 HTTP: chat open/join/revise (M6-16), staff invite accept/revoke (M4-03),
/// Admin announcement withdraw/delivery retry (M7-05), workforce allocate + machinery (M6-04).
/// </summary>
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "Shared")]
public class ActiveProjectBatch14EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Chat_Open_Join_And_Append_Revision()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var opened = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads",
            new ChatOpenThreadRequest("ContractorTeam"));
        var openedBody = await opened.Content.ReadAsStringAsync();
        Assert.True(opened.StatusCode == HttpStatusCode.OK, openedBody);
        var thread = JsonSerializer.Deserialize<ChatThreadSummaryDto>(openedBody, JsonOptions)!;
        Assert.Equal("ContractorTeam", thread.ThreadKind);

        using var supervisorClient = CreateClient(factory);
        AddActor(supervisorClient, SyntheticFixtureIds.SupervisorUserId);
        var join = await supervisorClient.PostAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{thread.ThreadId}/join",
            null);
        Assert.Equal(HttpStatusCode.OK, join.StatusCode);

        var post = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{thread.ThreadId}/messages",
            new ChatPostMessageRequest("Pour starts at 07:00"));
        var postBody = await post.Content.ReadAsStringAsync();
        Assert.True(post.StatusCode == HttpStatusCode.OK, postBody);
        var message = JsonSerializer.Deserialize<ChatMessageSummaryDto>(postBody, JsonOptions)!;

        var revise = await client.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{thread.ThreadId}/messages/{message.MessageId}/revisions",
            new ChatReviseMessageRequest("Pour starts at 07:30"));
        var reviseBody = await revise.Content.ReadAsStringAsync();
        Assert.True(revise.StatusCode == HttpStatusCode.OK, reviseBody);
        var revision = JsonSerializer.Deserialize<ChatMessageSummaryDto>(reviseBody, JsonOptions)!;
        Assert.Equal(2, revision.RevisionNo);
        Assert.Equal(message.MessageId, revision.RevisesMessageId);
        Assert.Equal("Pour starts at 07:30", revision.BodyText);
    }

    [Fact]
    public async Task Staff_Invite_Accept_And_Revoke()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        using var invitee = CreateClient(factory);
        AddActor(invitee, SyntheticFixtureIds.SupervisorUserId);

        var accept = await invitee.PostAsJsonAsync(
            $"/v1/contractor/staff-invites/{SyntheticStaffingFixture.SeedPendingInviteId}/accept",
            new StaffInviteAcceptRequest(SyntheticStaffingFixture.SeedPendingInviteId));
        var acceptBody = await accept.Content.ReadAsStringAsync();
        Assert.True(accept.StatusCode == HttpStatusCode.OK, acceptBody);
        Assert.Equal(
            "Accepted",
            JsonSerializer.Deserialize<StaffInvitationDto>(acceptBody, JsonOptions)!.Status);

        var create = await pm.PostAsJsonAsync(
            "/v1/contractor/staff-invites",
            new StaffInviteCreateRequest(
                "revoke.me@example.com",
                "+94771112233",
                "Revoke Candidate",
                "token-hash-revoke-me",
                "SiteSupervisor"));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var created = JsonSerializer.Deserialize<StaffInvitationDto>(createBody, JsonOptions)!;

        var revoke = await pm.PostAsync(
            $"/v1/contractor/staff-invites/{created.InvitationId}/revoke",
            null);
        var revokeBody = await revoke.Content.ReadAsStringAsync();
        Assert.True(revoke.StatusCode == HttpStatusCode.OK, revokeBody);
        Assert.Equal(
            "Revoked",
            JsonSerializer.Deserialize<StaffInvitationDto>(revokeBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Admin_Announcement_Delivery_Retry_Then_Withdraw()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.AdminUserId);

        var create = await client.PostAsJsonAsync(
            "/v1/admin/announcements",
            new AdminAnnouncementCreateRequest(
                "Batch 14 notice",
                "Delivery retry coverage.",
                "AllEligibleUsers"));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var draft = JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(createBody, JsonOptions)!;

        var publish = await client.PostAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/publish",
            null);
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);

        var list = await client.GetAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/delivery-attempts");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        using var doc = JsonDocument.Parse(listBody);
        Assert.True(doc.RootElement.GetArrayLength() >= 1);
        var attemptId = doc.RootElement[0].GetProperty("attemptId").GetGuid();

        var retry = await client.PostAsJsonAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/delivery-attempts/{attemptId}/retry",
            new AdminAnnouncementDeliveryRetryRequest(DeliverySucceeded: true));
        var retryBody = await retry.Content.ReadAsStringAsync();
        Assert.True(retry.StatusCode == HttpStatusCode.OK, retryBody);
        Assert.Equal(
            "Delivered",
            JsonSerializer.Deserialize<AdminAnnouncementDeliveryAttemptDto>(retryBody, JsonOptions)!
                .Status);

        var again = await client.PostAsJsonAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/delivery-attempts/{attemptId}/retry",
            new AdminAnnouncementDeliveryRetryRequest(DeliverySucceeded: true));
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var withdraw = await client.PostAsJsonAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/withdraw",
            new AdminAnnouncementWithdrawRequest("Superseded by later bulletin"));
        var withdrawBody = await withdraw.Content.ReadAsStringAsync();
        Assert.True(withdraw.StatusCode == HttpStatusCode.OK, withdrawBody);
        Assert.Equal(
            "Withdrawn",
            JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(withdrawBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Workforce_Allocate_And_Machinery_Feeds_Labour_Summary()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var allocate = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/workforce-allocations",
            new WorkforceAllocateRequest(
                SyntheticAttendanceFixture.CarpenterMemberId,
                SyntheticAttendanceFixture.SeedMusterDate,
                "Day"));
        var allocateBody = await allocate.Content.ReadAsStringAsync();
        Assert.True(allocate.StatusCode == HttpStatusCode.OK, allocateBody);
        Assert.Equal(
            SyntheticAttendanceFixture.CarpenterMemberId,
            JsonSerializer.Deserialize<WorkforceAllocationDto>(allocateBody, JsonOptions)!
                .WorkforceMemberId);

        var listed = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/workforce-allocations?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        using var allocDoc = JsonDocument.Parse(await listed.Content.ReadAsStringAsync());
        Assert.True(allocDoc.RootElement.GetArrayLength() >= 1);

        var rate = await client.PutAsJsonAsync(
            $"/v1/contractor/workforce/{SyntheticAttendanceFixture.CarpenterMemberId}/labour-rate",
            new LabourRateUpsertRequest(520_000_00L));
        var rateBody = await rate.Content.ReadAsStringAsync();
        Assert.True(rate.StatusCode == HttpStatusCode.OK, rateBody);
        Assert.Equal(
            52_000_000L,
            JsonSerializer.Deserialize<LabourRateDto>(rateBody, JsonOptions)!.DailyWageMinorUnits);

        var vendorId = Guid.Parse("f0111111-1111-4111-8111-111111111111");
        var machinery = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/machinery-rentals",
            new MachineryRentalRegisterRequest(
                "Tower Crane",
                vendorId,
                SyntheticAttendanceFixture.SeedMusterDate,
                DailyRateMinorUnits: 250_000_00L,
                OperatorIncluded: true));
        var machineryBody = await machinery.Content.ReadAsStringAsync();
        Assert.True(machinery.StatusCode == HttpStatusCode.OK, machineryBody);
        var rental = JsonSerializer.Deserialize<MachineryRentalDto>(machineryBody, JsonOptions)!;
        Assert.Equal("ActiveOnSite", rental.Status);

        var list = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/machinery-rentals");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var summary = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/labour-cost-summary?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        var summaryBody = await summary.Content.ReadAsStringAsync();
        Assert.True(summary.StatusCode == HttpStatusCode.OK, summaryBody);
        var ledger = JsonSerializer.Deserialize<PmDayLedgerDto>(summaryBody, JsonOptions)!;
        Assert.Equal(25_000_000L, ledger.MachineryAccrualMinorUnits);
        Assert.Contains(ledger.MachineryLines, l => l.EquipmentType == "Tower Crane");

        var demobilise = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/machinery-rentals/{rental.RentalId}/demobilise",
            null);
        var demobiliseBody = await demobilise.Content.ReadAsStringAsync();
        Assert.True(demobilise.StatusCode == HttpStatusCode.OK, demobiliseBody);
        Assert.Equal(
            "Demobilised",
            JsonSerializer.Deserialize<MachineryRentalDto>(demobiliseBody, JsonOptions)!.Status);

        var after = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/labour-cost-summary?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        var afterBody = await after.Content.ReadAsStringAsync();
        Assert.True(after.StatusCode == HttpStatusCode.OK, afterBody);
        Assert.Equal(
            0L,
            JsonSerializer.Deserialize<PmDayLedgerDto>(afterBody, JsonOptions)!.MachineryAccrualMinorUnits);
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
