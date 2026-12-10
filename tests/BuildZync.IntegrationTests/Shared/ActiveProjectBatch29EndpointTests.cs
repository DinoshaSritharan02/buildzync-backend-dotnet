using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.Communications;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Batch-29 HTTP: register synonym paths for conversations â†’ chat/threads.
/// </summary>
[Trait("Stakeholder", "Shared")]
public class ActiveProjectBatch29EndpointTests
{
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    [Fact]
    public async Task Conversations_List_And_Get_Match_Chat_Visibility()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var list = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/conversations");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);

        var threads = JsonSerializer.Deserialize<List<ChatThreadSummaryDto>>(listBody, JsonOptions);
        Assert.NotNull(threads);
        Assert.Single(threads!);
        Assert.Equal(SyntheticChatFixture.OwnerPmThreadId, threads[0].ThreadId);
        Assert.DoesNotContain(
            SyntheticChatFixture.InternalThreadId.ToString(),
            listBody,
            StringComparison.OrdinalIgnoreCase);

        var get = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/conversations/{SyntheticChatFixture.OwnerPmThreadId}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    [Fact]
    public async Task Conversations_Messages_Get_And_Post()
    {
        await using var factory = CreateFixtureHost();
        using var owner = CreateClient(factory);
        AddActor(owner, SyntheticFixtureIds.OwnerUserId);

        var post = await owner.PostAsJsonAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/conversations/{SyntheticChatFixture.OwnerPmThreadId}/messages",
            new ChatPostMessageRequest("Batch29 conversation synonym post", "en"));
        var postBody = await post.Content.ReadAsStringAsync();
        Assert.True(post.StatusCode == HttpStatusCode.OK, postBody);

        var list = await owner.GetAsync(
            $"/v1/projects/{SyntheticFixtureIds.ProjectId}/conversations/{SyntheticChatFixture.OwnerPmThreadId}/messages");
        var listBody = await list.Content.ReadAsStringAsync();
        Assert.True(list.StatusCode == HttpStatusCode.OK, listBody);
        var messages = JsonSerializer.Deserialize<List<ChatMessageSummaryDto>>(listBody, JsonOptions)!;
        Assert.True(messages.Count >= 2);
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
