using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AdminGovernance;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-20 HTTP: settings deactivate, announcement delivery-aggregate, invite expire.
/// </summary>
[Trait("Stakeholder", "Admin")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectBatch20EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Admin_Deactivate_Setting_And_Delivery_Aggregate()
    {
        await using var factory = CreateFixtureHost();
        using var admin = CreateClient(factory);
        AddActor(admin, SyntheticFixtureIds.AdminUserId);

        var deactivate = await admin.PostAsJsonAsync(
            "/v1/admin/settings/supportContactEmail/deactivate",
            new AdminSettingDeactivateRequest(1));
        var deactivateBody = await deactivate.Content.ReadAsStringAsync();
        Assert.True(deactivate.StatusCode == HttpStatusCode.OK, deactivateBody);
        var setting = JsonSerializer.Deserialize<AdminOperationalSettingDto>(deactivateBody, JsonOptions)!;
        Assert.False(setting.IsActive);
        Assert.Equal(2, setting.RowVersion);

        var create = await admin.PostAsJsonAsync(
            "/v1/admin/announcements",
            new AdminAnnouncementCreateRequest(
                "Delivery aggregate bulletin",
                "All channels queued then delivered.",
                "AllEligibleUsers"));
        var createBody = await create.Content.ReadAsStringAsync();
        Assert.True(create.StatusCode == HttpStatusCode.OK, createBody);
        var draft = JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(createBody, JsonOptions)!;

        var publish = await admin.PostAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/publish",
            null);
        var publishBody = await publish.Content.ReadAsStringAsync();
        Assert.True(publish.StatusCode == HttpStatusCode.OK, publishBody);

        var attempts = await admin.GetAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/delivery-attempts");
        var attemptsBody = await attempts.Content.ReadAsStringAsync();
        Assert.True(attempts.StatusCode == HttpStatusCode.OK, attemptsBody);
        var attemptList = JsonSerializer.Deserialize<List<AdminAnnouncementDeliveryAttemptDto>>(
            attemptsBody, JsonOptions)!;
        Assert.NotEmpty(attemptList);

        foreach (var attempt in attemptList)
        {
            var ack = await admin.PostAsJsonAsync(
                $"/v1/admin/announcements/{draft.AnnouncementId}/delivery-attempts/{attempt.AttemptId}/retry",
                new AdminAnnouncementDeliveryRetryRequest(DeliverySucceeded: true));
            Assert.True(ack.IsSuccessStatusCode, await ack.Content.ReadAsStringAsync());
        }

        var aggregate = await admin.PostAsync(
            $"/v1/admin/announcements/{draft.AnnouncementId}/delivery-aggregate",
            null);
        var aggregateBody = await aggregate.Content.ReadAsStringAsync();
        Assert.True(aggregate.StatusCode == HttpStatusCode.OK, aggregateBody);
        Assert.Equal(
            "Delivered",
            JsonSerializer.Deserialize<AdminAnnouncementSummaryDto>(aggregateBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Staff_Invite_Expire_When_Past_Expiry()
    {
        await using var factory = CreateFixtureHost();
        using var pm = CreateClient(factory);
        AddActor(pm, SyntheticFixtureIds.ContractorPmUserId);

        var expire = await pm.PostAsJsonAsync(
            $"/v1/contractor/staff-invites/{SyntheticStaffingFixture.SeedPendingInviteId}/expire",
            new StaffInviteExpireRequest(AsOfUtc: DateTimeOffset.Parse("2031-01-02T00:00:00Z")));
        var expireBody = await expire.Content.ReadAsStringAsync();
        Assert.True(expire.StatusCode == HttpStatusCode.OK, expireBody);
        Assert.Equal(
            "Expired",
            JsonSerializer.Deserialize<StaffInvitationDto>(expireBody, JsonOptions)!.Status);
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
