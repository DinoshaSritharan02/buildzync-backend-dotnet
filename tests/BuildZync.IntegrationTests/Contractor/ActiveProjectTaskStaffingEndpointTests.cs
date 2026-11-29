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
/// Batch-12 HTTP: task assign/start/progress, staffing grants/invites, evidence download grants.
/// </summary>
[Trait("Stakeholder", "Contractor")]
[Trait("Stakeholder", "SiteSupervisor")]
public class ActiveProjectTaskStaffingEndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Progress_Update_Then_Rejects_Identical_Double_Count()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var update = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationSlabTaskId}/progress",
            new TaskProgressRequest(55, ExpectedRowVersion: 1));
        var updateBody = await update.Content.ReadAsStringAsync();
        Assert.True(update.StatusCode == HttpStatusCode.OK, updateBody);
        var receipt = JsonSerializer.Deserialize<TaskExecutionReceiptDto>(updateBody, JsonOptions)!;
        Assert.Equal(55, receipt.CompletionPct);
        Assert.Equal(2, receipt.RowVersion);

        var duplicate = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.FoundationSlabTaskId}/progress",
            new TaskProgressRequest(55, ExpectedRowVersion: receipt.RowVersion));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Contains(
            "EXEC_DOUBLE_COUNT",
            await duplicate.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unassign_Reassign_Then_Supervisor_Starts_Beam_Task()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var unassign = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.SuperstructureBeamTaskId}/unassign",
            new TaskUnassignRequest(1));
        var unassignBody = await unassign.Content.ReadAsStringAsync();
        Assert.True(unassign.StatusCode == HttpStatusCode.OK, unassignBody);

        var assign = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.SuperstructureBeamTaskId}/assign",
            new TaskAssignRequest(SyntheticFixtureIds.SupervisorUserId, ExpectedRowVersion: 2));
        var assignBody = await assign.Content.ReadAsStringAsync();
        Assert.True(assign.StatusCode == HttpStatusCode.OK, assignBody);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var start = await client.PostAsJsonAsync(
            $"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/tasks/{SyntheticPlanningFixture.SuperstructureBeamTaskId}/start",
            new TaskStartRequest(3));
        var startBody = await start.Content.ReadAsStringAsync();
        Assert.True(start.StatusCode == HttpStatusCode.OK, startBody);
        Assert.Equal(
            "InProgress",
            JsonSerializer.Deserialize<TaskExecutionReceiptDto>(startBody, JsonOptions)!.Status);
    }

    [Fact]
    public async Task Staff_Assign_Revoke_And_Invite_Never_Leak_Token()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var list = await client.GetAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/staff-assignments");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        Assert.Contains(
            SyntheticFixtureIds.SupervisorUserId.ToString(),
            listBody,
            StringComparison.OrdinalIgnoreCase);

        var assign = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/staff-assignments",
            new StaffAssignRequest(SyntheticFixtureIds.UnassignedSupervisorUserId));
        var assignBody = await assign.Content.ReadAsStringAsync();
        Assert.True(assign.StatusCode == HttpStatusCode.OK, assignBody);
        var grant = JsonSerializer.Deserialize<StaffAssignmentDto>(assignBody, JsonOptions)!;
        Assert.True(grant.IsActive);

        var revoke = await client.PostAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/staff-assignments/{grant.AssignmentId}/revoke",
            null);
        var revokeBody = await revoke.Content.ReadAsStringAsync();
        Assert.True(revoke.StatusCode == HttpStatusCode.OK, revokeBody);
        Assert.False(JsonSerializer.Deserialize<StaffAssignmentDto>(revokeBody, JsonOptions)!.IsActive);

        var invite = await client.PostAsJsonAsync(
            "/v1/contractor/staff-invites",
            new StaffInviteCreateRequest(
                "new.supervisor@example.com",
                "+94771234567",
                "Ruwan Perera",
                InviteTokenHash: Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("opaque-invite")))));
        var inviteBody = await invite.Content.ReadAsStringAsync();
        Assert.True(invite.StatusCode == HttpStatusCode.OK, inviteBody);
        Assert.DoesNotContain("inviteTokenHash", inviteBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("opaque-invite", inviteBody, StringComparison.Ordinal);

        var invites = await client.GetAsync("/v1/contractor/staff-invites");
        var invitesBody = await invites.Content.ReadAsStringAsync();
        Assert.True(invites.StatusCode == HttpStatusCode.OK, invitesBody);
        Assert.DoesNotContain("inviteTokenHash", invitesBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Download_Grant_Issued_Without_Object_Key_Or_Public_Url()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var intent = await client.PostAsJsonAsync(
            $"/v1/files/upload-sessions?projectId={SyntheticFixtureIds.ProjectId}",
            new MediaUploadSessionRequest(
                SyntheticPlanningFixture.FoundationSlabTaskId,
                "image/jpeg",
                40_000));
        var session = JsonSerializer.Deserialize<MediaUploadSessionDto>(
            await intent.Content.ReadAsStringAsync(), JsonOptions)!;

        var assetId = Guid.NewGuid();
        var complete = await client.PostAsJsonAsync(
            $"/v1/files/{assetId}/complete",
            new MediaCompleteUploadRequest(
                session.IntentId,
                "private/projects/colombo/evidence/slab-01.jpg",
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("bytes"))),
                "SupervisorInternal"));
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);

        var grant = await client.PostAsync($"/v1/files/{assetId}/download-grants", null);
        var grantBody = await grant.Content.ReadAsStringAsync();
        Assert.True(grant.StatusCode == HttpStatusCode.OK, grantBody);
        var dto = JsonSerializer.Deserialize<MediaDownloadGrantDto>(grantBody, JsonOptions)!;
        Assert.Equal(assetId, dto.FileAssetId);
        Assert.Equal("authorised-download", dto.Purpose);
        Assert.DoesNotContain("objectKey", grantBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://", grantBody, StringComparison.OrdinalIgnoreCase);

        client.DefaultRequestHeaders.Remove(ActiveProjectReadEndpoints.SyntheticUserIdHeader);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);
        var ownerDenied = await client.PostAsync($"/v1/files/{assetId}/download-grants", null);
        Assert.Equal(HttpStatusCode.Forbidden, ownerDenied.StatusCode);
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
