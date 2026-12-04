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
/// Batch-23 HTTP: outbox enqueue/get, task execution, chat thread, admin announcement,
/// workforce member, staff assignment detail.
/// </summary>
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "SiteSupervisor")]
public class ActiveProjectBatch23EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Notification_Outbox_Enqueue_Get_And_Duplicate_409()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var getSeed = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox/{SyntheticChatFixture.SeedOutboxEntryId}");
        var seedBody = await getSeed.Content.ReadAsStringAsync();
        Assert.True(getSeed.StatusCode == HttpStatusCode.OK, seedBody);
        Assert.Equal(
            SyntheticChatFixture.SeedOutboxEntryId,
            JsonSerializer.Deserialize<NotificationOutboxEntryDto>(seedBody, JsonOptions)!.EntryId);

        var enqueue = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox",
            new NotificationOutboxEnqueueRequest(
                SyntheticChatFixture.OwnerPmThreadId,
                Guid.Parse("c0999999-9999-4999-8999-999999999999"),
                SyntheticFixtureIds.OwnerUserId,
                "InApp"));
        var enqueueBody = await enqueue.Content.ReadAsStringAsync();
        Assert.True(enqueue.StatusCode == HttpStatusCode.OK, enqueueBody);
        var created = JsonSerializer.Deserialize<NotificationOutboxEntryDto>(enqueueBody, JsonOptions)!;
        Assert.Equal("Queued", created.Status);

        var duplicate = await pm.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/notification-outbox",
            new NotificationOutboxEnqueueRequest(
                SyntheticChatFixture.OwnerPmThreadId,
                Guid.Parse("c0999999-9999-4999-8999-999999999999"),
                SyntheticFixtureIds.OwnerUserId,
                "InApp"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains(
            "CHAT_DUPLICATE_OUTBOX",
            await duplicate.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Get_Task_Execution_And_Chat_Thread()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var execution = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/execution");
        var executionBody = await execution.Content.ReadAsStringAsync();
        Assert.True(execution.StatusCode == HttpStatusCode.OK, executionBody);
        var dto = JsonSerializer.Deserialize<TaskExecutionReceiptDto>(executionBody, JsonOptions)!;
        Assert.Equal(SyntheticPlanningFixture.FoundationColumnTaskId, dto.TaskId);
        Assert.Equal(80, dto.CompletionPct);

        var thread = await pm.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/threads/{SyntheticChatFixture.OwnerPmThreadId}");
        var threadBody = await thread.Content.ReadAsStringAsync();
        Assert.True(thread.StatusCode == HttpStatusCode.OK, threadBody);
        Assert.Equal(
            SyntheticChatFixture.OwnerPmThreadId,
            JsonSerializer.Deserialize<ChatThreadSummaryDto>(threadBody, JsonOptions)!.ThreadId);
    }

    [Fact]
    public async Task Admin_Announcement_Workforce_And_Staff_Assignment_Gets()
    {
        await using var factory = CreateFixtureHost();
        using var admin = CreateClient(factory);
        AddActor(admin, SyntheticFixtureIds.AdminUserId);

        var announcement = await admin.GetAsync(
            $"/v1/admin/announcements/{SyntheticAdminFixture.SeedAnnouncementId}");
        var announcementBody = await announcement.Content.ReadAsStringAsync();
        Assert.True(announcement.StatusCode == HttpStatusCode.OK, announcementBody);
        Assert.Equal(
            SyntheticAdminFixture.SeedAnnouncementId,
            JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(announcementBody, JsonOptions)!
                .AnnouncementId);
        Assert.DoesNotContain("deliveryBody", announcementBody, StringComparison.OrdinalIgnoreCase);

        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var member = await pm.GetAsync(
            $"/v1/contractor/workforce/{SyntheticAttendanceFixture.MasonMemberId}");
        var memberBody = await member.Content.ReadAsStringAsync();
        Assert.True(member.StatusCode == HttpStatusCode.OK, memberBody);
        Assert.Equal(
            SyntheticAttendanceFixture.MasonMemberId,
            JsonSerializer.Deserialize<WorkforceMemberDto>(memberBody, JsonOptions)!.WorkforceMemberId);
        Assert.DoesNotContain("wage", memberBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DailyWage", memberBody, StringComparison.OrdinalIgnoreCase);

        var assignment = await pm.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/staff-assignments/{SyntheticStaffingFixture.SeedSupervisorAssignmentId}");
        var assignmentBody = await assignment.Content.ReadAsStringAsync();
        Assert.True(assignment.StatusCode == HttpStatusCode.OK, assignmentBody);
        var staff = JsonSerializer.Deserialize<StaffAssignmentDto>(assignmentBody, JsonOptions)!;
        Assert.Equal(SyntheticStaffingFixture.SeedSupervisorAssignmentId, staff.AssignmentId);
        Assert.True(staff.IsActive);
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
