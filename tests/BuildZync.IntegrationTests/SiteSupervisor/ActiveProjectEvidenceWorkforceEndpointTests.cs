using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.FieldOperations;
using BuildZync.Contracts.Modules.PlanningQuality;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-10 HTTP: evidence upload â†’ task complete, workforce, labour ledger, milestone accept.
/// </summary>
[Trait("Stakeholder", "SiteSupervisor")]
[Trait("Stakeholder", "Owner")]
[Trait("Stakeholder", "Contractor")]
public class ActiveProjectEvidenceWorkforceEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Upload_Intent_Complete_Then_Supervisor_Task_Complete()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var intent = await client.PostAsJsonAsync(
            $"/v1/files/upload-sessions?projectId={SyntheticFixtureIds.ProjectId}",
            new MediaUploadSessionRequest(
                SyntheticPlanningFixture.FoundationColumnTaskId,
                "image/jpeg",
                120_000));
        var intentBody = await intent.Content.ReadAsStringAsync();
        Assert.True(intent.StatusCode == HttpStatusCode.OK, intentBody);
        var session = JsonSerializer.Deserialize<MediaUploadSessionDto>(intentBody, JsonOptions)!;
        Assert.Equal("Pending", session.Status);

        var assetId = Guid.NewGuid();
        var sha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("evidence-bytes")));
        var complete = await client.PostAsJsonAsync(
            $"/v1/files/{assetId}/complete",
            new MediaCompleteUploadRequest(
                session.IntentId,
                "private/projects/colombo/evidence/col-01.jpg",
                sha,
                "SupervisorInternal"));
        var completeBody = await complete.Content.ReadAsStringAsync();
        Assert.True(complete.StatusCode == HttpStatusCode.OK, completeBody);
        var asset = JsonSerializer.Deserialize<MediaAssetDto>(completeBody, JsonOptions)!;
        Assert.Equal(assetId, asset.AssetId);
        Assert.DoesNotContain("objectKey", completeBody, StringComparison.OrdinalIgnoreCase);

        var submit = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/complete",
            new TaskCompleteRequest(session.IntentId, asset.AssetId, ExpectedRowVersion: 1));
        var submitBody = await submit.Content.ReadAsStringAsync();
        Assert.True(submit.StatusCode == HttpStatusCode.OK, submitBody);
        var receipt = JsonSerializer.Deserialize<TaskExecutionReceiptDto>(submitBody, JsonOptions)!;
        Assert.Equal("ReadyForInspection", receipt.Status);
        Assert.Equal("Submitted", receipt.EvidenceReviewState);
        Assert.NotNull(receipt.EvidenceId);

        // Retry complete on same intent must not false-submit evidence again.
        var retry = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationColumnTaskId}/complete",
            new TaskCompleteRequest(session.IntentId, asset.AssetId, ExpectedRowVersion: receipt.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, retry.StatusCode);
        Assert.Contains(
            "MEDIA_EVIDENCE_ALREADY_SUBMITTED",
            await retry.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Public_Url_Object_Key_Rejected_On_Complete()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var intent = await client.PostAsJsonAsync(
            $"/v1/files/upload-sessions?projectId={SyntheticFixtureIds.ProjectId}",
            new MediaUploadSessionRequest(
                SyntheticPlanningFixture.FoundationSlabTaskId,
                "image/png",
                50_000));
        var session = JsonSerializer.Deserialize<MediaUploadSessionDto>(
            await intent.Content.ReadAsStringAsync(), JsonOptions)!;

        var response = await client.PostAsJsonAsync(
            $"/v1/files/{Guid.NewGuid()}/complete",
            new MediaCompleteUploadRequest(
                session.IntentId,
                "https://cdn.example.com/photo.png",
                "abc",
                "SupervisorInternal"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "MEDIA_PUBLIC_URL_FORBIDDEN",
            await response.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Owner_Accepts_Foundation_Milestone_UnderReview()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/accept",
            new MilestoneAcceptRequest(1));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        Assert.Equal(
            "CompletedAccepted",
            JsonSerializer.Deserialize<MilestoneExecutionDto>(body, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Workforce_List_And_Register_Has_No_Login()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var list = await client.GetAsync("/v1/contractor/workforce");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        var members = JsonSerializer.Deserialize<List<WorkforceMemberDto>>(listBody, JsonOptions);
        Assert.NotNull(members);
        Assert.True(members!.Count >= 2);
        Assert.DoesNotContain("userId", listBody, StringComparison.OrdinalIgnoreCase);

        var register = await client.PostAsJsonAsync(
            "/v1/contractor/workforce",
            new WorkforceRegisterRequest("Sunil Fernando", "Electrician", 480_000_00L));
        var registerBody = await register.Content.ReadAsStringAsync();
        Assert.True(register.StatusCode == HttpStatusCode.OK, registerBody);
        Assert.Equal(
            "Electrician",
            JsonSerializer.Deserialize<WorkforceMemberDto>(registerBody, JsonOptions)!.TradeType);
    }

    [Fact]
    public async Task Labour_Cost_Summary_Includes_Private_Wages_For_Pm_Only()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var response = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/labour-cost-summary?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        using var doc = JsonDocument.Parse(body);
        Assert.True(doc.RootElement.TryGetProperty("labourAccrualMinorUnits", out _));
        Assert.True(doc.RootElement.TryGetProperty("workforceLines", out var lines));
        Assert.True(lines.GetArrayLength() >= 1);
        Assert.Contains("dailyWageMinorUnits", body, StringComparison.OrdinalIgnoreCase);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var owner = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/labour-cost-summary?date={SyntheticAttendanceFixture.SeedMusterDate:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.Forbidden, owner.StatusCode);
    }

    [Fact]
    public async Task Attendance_CheckIn_Records_Day_Present()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var response = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/attendance/check-in",
            new AttendanceCheckInRequest(
                SyntheticAttendanceFixture.CarpenterMemberId,
                new DateOnly(2026, 11, 27)));
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);
        var row = JsonSerializer.Deserialize<AttendanceRecordDto>(body, JsonOptions)!;
        Assert.True(row.IsPresent);
        Assert.Equal("Day", row.ShiftType);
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
