using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildZync.Api;
using BuildZync.Api.Endpoints.ActiveProject;
using BuildZync.Application.Features.AiServices;
using BuildZync.Application.TestSupport;
using BuildZync.Contracts.Modules.AiServices;
using BuildZync.Domain.Common;
using BuildZync.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;
using Xunit.Abstractions;

namespace BuildZync.IntegrationTests.Ai;

public sealed class TrilingualAiIntegrationTests
{
    private readonly ITestOutputHelper? _output;

    public TrilingualAiIntegrationTests(ITestOutputHelper? output = null)
    {
        _output = output;
    }
    private const string ModelOnlyConnectionString =
        "Host=127.0.0.1;Port=9;Database=buildzync_model_check;Username=model;Password=unused";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task Transcribe_voice_daily_log_returns_draft_and_never_auto_submits()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var payload = new VoiceDailyLogDraftRequest(
            VoiceTranscript: "இன்று காலை 8:00 மணிக்கு தூண்கள் C1 முதல் C8 வரை கான்கிரீட் போடப்பட்டது. 14 பேர் வேலை செய்தனர். மழை இல்லை.",
            InputLocale: "தமிழ்",
            ConsentRecorded: true);

        using var response = await client.PostAsJsonAsync($"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/ai/daily-log-transcribe", payload);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var result = JsonSerializer.Deserialize<VoiceDailyLogDraftResponse>(body, JsonOptions);
        Assert.NotNull(result);
        Assert.Equal("ta", result.DetectedLocale);
        Assert.Equal("Draft", result.ReviewState);
        Assert.False(result.AutoSubmitted);
        Assert.True(result.HumanReviewRequired);
        Assert.Equal(14, result.Draft.LabourHeadcount);
    }

    [Fact]
    public async Task Voice_daily_log_synonym_route_works()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        var payload = new VoiceDailyLogDraftRequest(
            VoiceTranscript: "අද උදෑසන 8:00 ට බිම් මහලේ කොලම් C1 සිට C8 දක්වා කොන්ක්‍රීට් දැමීම අවසන් විය. කම්කරුවන් 14ක් වැඩ කළා. වර්ෂාව නැත.",
            InputLocale: "සිංහල",
            ConsentRecorded: true);

        using var response = await client.PostAsJsonAsync($"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/daily-reports/ai/voice-draft", payload);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var result = JsonSerializer.Deserialize<VoiceDailyLogDraftResponse>(body, JsonOptions);
        Assert.NotNull(result);
        Assert.Equal("si", result.DetectedLocale);
        Assert.False(result.AutoSubmitted);
        Assert.True(result.HumanReviewRequired);
    }

    [Fact]
    public async Task Translate_chat_message_returns_translation_and_never_auto_sends()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var payload = new TranslateChatMessageRequest(
            DraftText: "இன்று காலை கான்கிரீட் போடப்பட்டது",
            TargetLocale: "en");

        using var response = await client.PostAsJsonAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/translate", payload);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var result = JsonSerializer.Deserialize<TranslateChatMessageResponse>(body, JsonOptions);
        Assert.NotNull(result);
        Assert.Equal("ta", result.SourceLocale);
        Assert.Equal("en", result.TargetLocale);
        Assert.False(result.AutoSent);
        Assert.True(result.HumanReviewRequired);
        Assert.NotEmpty(result.TranslatedText);
    }

    [Fact]
    public async Task Formalize_chat_draft_polishes_text_and_never_auto_sends()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var payload = new FormalizeChatDraftRequest(
            DraftText: "done pouring 8 columns today 14 guys worked",
            TargetLocale: "en");

        using var response = await client.PostAsJsonAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/formalize", payload);
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var result = JsonSerializer.Deserialize<FormalizeChatDraftResponse>(body, JsonOptions);
        Assert.NotNull(result);
        Assert.False(result.AutoSent);
        Assert.True(result.HumanReviewRequired);
        Assert.NotEmpty(result.FormalizedText);
        Assert.Equal("en", result.TargetLocale);
    }

    [Fact]
    public async Task Owner_mobile_parity_endpoints_return_successful_ai_results()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        // Owner Translate
        var transPayload = new TranslateChatMessageRequest(
            DraftText: "Work proceeding on schedule",
            TargetLocale: "ta");
        using var transRes = await client.PostAsJsonAsync($"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/chat/translate", transPayload);
        var transBody = await transRes.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, transRes.StatusCode);

        var transResult = JsonSerializer.Deserialize<TranslateChatMessageResponse>(transBody, JsonOptions);
        Assert.NotNull(transResult);
        Assert.Equal("en", transResult.SourceLocale);
        Assert.Equal("ta", transResult.TargetLocale);

        // Owner Formalize
        var formPayload = new FormalizeChatDraftRequest(
            DraftText: "send report soon",
            TargetLocale: "en");
        using var formRes = await client.PostAsJsonAsync($"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/chat/formalize", formPayload);
        var formBody = await formRes.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, formRes.StatusCode);

        var formResult = JsonSerializer.Deserialize<FormalizeChatDraftResponse>(formBody, JsonOptions);
        Assert.NotNull(formResult);
        Assert.NotEmpty(formResult.FormalizedText);
    }

    [Fact]
    public async Task Unauthorized_actor_is_forbidden_from_supervisor_daily_log()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        // Owner tries to access supervisor-only endpoint
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var payload = new VoiceDailyLogDraftRequest(
            VoiceTranscript: "Test voice transcript",
            InputLocale: "en",
            ConsentRecorded: true);

        using var response = await client.PostAsJsonAsync($"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/ai/daily-log-transcribe", payload);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private const string SamplePngDataUrl =
        "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=";

    [Fact]
    public async Task Owner_visual_milestone_precheck_returns_four_checks_and_never_auto_approves()
    {
        await using var factory = CreateFixtureHost(configureVisionStub: true);
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.OwnerUserId);

        var payload = new VisualMilestonePrecheckRequest(
            StageHint: "Foundation & Earthworks",
            PhotoAssetIds: new() { SamplePngDataUrl });

        using var response = await client.PostAsJsonAsync(
            $"/v1/owner/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/ai/visual-precheck",
            payload);

        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, body);

        var result = JsonSerializer.Deserialize<VisualMilestonePrecheckResponse>(body, JsonOptions);
        Assert.NotNull(result);
        Assert.False(result.AutoApproved, "M5-12 invariant: AI pre-check must NEVER auto-sign off or accept milestone.");
        Assert.True(result.HumanReviewRequired);
        Assert.Equal(4, result.CheckItems.Count);
        Assert.Contains("Visual photo aid only", result.Disclaimer);
        Assert.Contains("not structural certification", result.Disclaimer);
        Assert.True(result.ReadinessScore > 0);
    }

    [Fact]
    public async Task Contractor_visual_milestone_precheck_fails_closed_without_configured_vision_ai()
    {
        await using var factory = CreateFixtureHost(configureVisionStub: false);
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.ContractorPmUserId);

        var payload = new VisualMilestonePrecheckRequest(
            StageHint: "Columns",
            PhotoAssetIds: new() { SamplePngDataUrl });

        using var response = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/ai/visual-precheck",
            payload);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
    }

    [Fact]
    public async Task Live_demonstration_trilingual_ai_outputs()
    {
        await using var factory = CreateFixtureHost();
        using var client = CreateClient(factory);
        AddActor(client, SyntheticFixtureIds.SupervisorUserId);

        _output?.WriteLine("================================================================================");
        _output?.WriteLine(">>> BUILDZYNC LIVE TRILINGUAL AI EXECUTION RESULTS <<<");
        _output?.WriteLine("================================================================================");

        // 1. CHAT TRANSLATE TEST (Tamil -> English)
        var translateReq = new TranslateChatMessageRequest(
            DraftText: "இன்று காலை 8:00 மணிக்கு தூண்கள் C1 முதல் C8 வரை கான்கிரீட் போடப்பட்டது. 14 பேர் வேலை செய்தனர்.",
            TargetLocale: "en");

        using var transRes = await client.PostAsJsonAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/translate", translateReq);
        var transBody = await transRes.Content.ReadAsStringAsync();
        _output?.WriteLine("\n[1. LIVE CHAT TRANSLATE (Tamil -> English)]");
        _output?.WriteLine($"Status: {transRes.StatusCode}");
        _output?.WriteLine($"Response JSON:\n{transBody}");

        // 2. CHAT FORMALIZE TEST (Informal Draft -> Professional English)
        var formalizeReq = new FormalizeChatDraftRequest(
            DraftText: "done pouring 8 columns today 14 guys worked well no rain",
            TargetLocale: "en");

        using var formRes = await client.PostAsJsonAsync($"/v1/projects/{SyntheticFixtureIds.ProjectId}/chat/formalize", formalizeReq);
        var formBody = await formRes.Content.ReadAsStringAsync();
        _output?.WriteLine("\n[2. LIVE CHAT FORMALIZE (Site Draft -> Professional English)]");
        _output?.WriteLine($"Status: {formRes.StatusCode}");
        _output?.WriteLine($"Response JSON:\n{formBody}");

        // 3. VOICE DAILY LOG DRAFT TEST (Tamil Voice -> Structured Daily Log)
        var voiceReq = new VoiceDailyLogDraftRequest(
            VoiceTranscript: "இன்று காலை 8:30 மணிக்கு தூண்கள் C1 முதல் C8 வரை கான்கிரீட் போடப்பட்டது. 14 தொழிலாளர்கள் வேலை செய்தனர். மழை இல்லை.",
            InputLocale: "தமிழ்",
            ConsentRecorded: true);

        using var voiceRes = await client.PostAsJsonAsync($"/v1/supervisor/projects/{SyntheticFixtureIds.ProjectId}/ai/daily-log-transcribe", voiceReq);
        var voiceBody = await voiceRes.Content.ReadAsStringAsync();
        _output?.WriteLine("\n[3. LIVE VOICE DAILY-LOG TRANSCRIBE (Tamil Voice -> Structured Report)]");
        _output?.WriteLine($"Status: {voiceRes.StatusCode}");
        _output?.WriteLine($"Response JSON:\n{voiceBody}");

        // 4. VISUAL MILESTONE PRECHECK (Milestone Photos -> 4 Advisory Checks)
        var precheckReq = new VisualMilestonePrecheckRequest(
            StageHint: "Foundation and Column Reinforcement",
            PhotoAssetIds: new List<string> { "asset-col-01", "asset-col-02" });

        using var checkRes = await client.PostAsJsonAsync(
            $"/v1/contractor/projects/{SyntheticFixtureIds.ProjectId}/milestones/{SyntheticFixtureIds.FoundationMilestoneId}/ai/visual-precheck",
            precheckReq);
        var checkBody = await checkRes.Content.ReadAsStringAsync();
        _output?.WriteLine("\n[4. LIVE VISUAL MILESTONE PRECHECK (Advisory Checks + Disclaimer)]");
        _output?.WriteLine($"Status: {checkRes.StatusCode}");
        _output?.WriteLine($"Response JSON:\n{checkBody}");
        _output?.WriteLine("================================================================================\n");
    }

    private static void AddActor(HttpClient client, Guid userId) =>
        client.DefaultRequestHeaders.Add(
            ActiveProjectReadEndpoints.SyntheticUserIdHeader,
            userId.ToString());

    private static WebApplicationFactory<Program> CreateFixtureHost(bool configureVisionStub = false)
    {
        var dbName = "TrilingualAiDb_" + Guid.NewGuid().ToString("N");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting($"ConnectionStrings:{BuildZyncConnection.Name}", ModelOnlyConnectionString);
            builder.UseSetting(SyntheticFixtureEnvironment.EnableConfigKey, "true");
            builder.ConfigureServices(services =>
            {
                if (configureVisionStub)
                {
                    services.RemoveAll<IGeminiApiClient>();
                    services.AddSingleton<IGeminiApiClient>(new StubVisionGeminiClient());
                }

                foreach (var descriptor in services
                             .Where(d =>
                                 d.ServiceType == typeof(BuildZyncDbContext) ||
                                 d.ServiceType == typeof(DbContextOptions<BuildZyncDbContext>) ||
                                 (d.ServiceType.IsGenericType &&
                                  d.ServiceType.GetGenericTypeDefinition().FullName ==
                                  "Microsoft.EntityFrameworkCore.DbContextOptions`1" &&
                                  d.ServiceType.GenericTypeArguments[0] == typeof(BuildZyncDbContext)) ||
                                 d.ServiceType.FullName?.Contains("BuildZyncDbContext", StringComparison.Ordinal) == true)
                             .ToList())
                {
                    services.Remove(descriptor);
                }

                services.AddDbContext<BuildZyncDbContext>(
                    options => options
                        .UseInMemoryDatabase(dbName)
                        .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)),
                    contextLifetime: ServiceLifetime.Scoped,
                    optionsLifetime: ServiceLifetime.Singleton);
            });
        });
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private sealed class StubVisionGeminiClient : IGeminiApiClient
    {
        public bool IsConfigured => true;

        public string ModelId => "gemini-2.5-flash";

        public Task<string?> GenerateContentAsync(
            string prompt,
            string? systemInstruction = null,
            string? audioBase64 = null,
            string? audioMimeType = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> GenerateContentAsync(
            string prompt,
            string? systemInstruction,
            string? audioBase64,
            string? audioMimeType,
            IReadOnlyList<GeminiInlineMedia>? mediaAttachments,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>("""
            {
              "readinessScore": 78,
              "stageContextAlignment": "Foundation steel and earthworks align visually with stage expectations.",
              "summary": "Uploaded site image confirms prepared trench formwork and reinforcing steel bars.",
              "checkItems": [
                { "category": "Site & Stage Authenticity", "observation": "Construction stage visually confirmed.", "passed": true },
                { "category": "Workmanship & Structural Detail", "observation": "Rebar placement visible.", "passed": true },
                { "category": "Photographic Clarity", "observation": "Lighting and focus adequate.", "passed": true },
                { "category": "Site Safety & Housekeeping", "observation": "Safety signage not clearly visible.", "passed": false }
              ]
            }
            """);
    }
}
