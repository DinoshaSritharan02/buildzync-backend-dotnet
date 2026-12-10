using BuildZync.Application.Features.AiServices;
using BuildZync.Contracts.Modules.AiServices;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Advisory;
using BuildZync.Domain.Modules.Projects;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace BuildZync.Application.Tests;

public class TrilingualFieldAndChatAiServiceTests
{
    private readonly InMemoryTrilingualAiStore _store;
    private readonly MockGeminiApiClient _gemini;
    private readonly TrilingualFieldAndChatAiService _service;
    private readonly ActorContext _supervisor;
    private readonly ActorContext _contractorPm;
    private readonly ActorContext _projectOwner;
    private readonly string _projectId = "prj_m5_test";

    public TrilingualFieldAndChatAiServiceTests()
    {
        _store = new InMemoryTrilingualAiStore();
        _gemini = new MockGeminiApiClient();
        _service = new TrilingualFieldAndChatAiService(
            _store,
            _gemini,
            NullLogger<TrilingualFieldAndChatAiService>.Instance);

        var supId = Guid.NewGuid();
        var pmId = Guid.NewGuid();
        var ownerId = Guid.NewGuid();
        var orgId = Guid.NewGuid();

        _supervisor = new ActorContext(supId, ActorRole.SiteSupervisor, orgId, Array.Empty<Guid>(), false);
        _contractorPm = new ActorContext(pmId, ActorRole.ContractorPm, orgId, Array.Empty<Guid>(), false);
        _projectOwner = new ActorContext(ownerId, ActorRole.ProjectOwner, null, Array.Empty<Guid>(), false);

        _store.SeedProject(new Project
        {
            Id = _projectId,
            ProjectCode = "PRJ-M5",
            Title = "Colombo Residential Construction",
            ProjectType = "Residential",
            OwnerUserId = ownerId.ToString(),
            AwardedContractorOrgId = orgId.ToString(),
            Status = "ACTIVE",
            District = "Colombo",
            Location = "Kollupitiya",
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            RowVersion = 1L
        });
    }

    [Fact]
    public async Task Voice_daily_log_in_Tamil_extracts_structured_draft_and_fails_closed_against_auto_submit()
    {
        var transcript = "இன்று காலை 8:00 மணிக்கு தூண்கள் C1 முதல் C8 வரை கான்கிரீட் போடப்பட்டது. 14 பேர் வேலை செய்தனர். மழை இல்லை.";
        var req = new VoiceDailyLogDraftRequest(
            VoiceTranscript: transcript,
            InputLocale: "தமிழ்",
            ConsentRecorded: true);

        var result = await _service.DraftDailyLogFromVoiceAsync(_supervisor, _projectId, req, CancellationToken.None);

        Assert.True(result.Succeeded);
        var resp = result.Value!;
        Assert.Equal("ta", resp.DetectedLocale);
        Assert.Equal(transcript, resp.RawTranscript);
        Assert.Equal("Draft", resp.ReviewState);
        Assert.False(resp.AutoSubmitted);
        Assert.True(resp.HumanReviewRequired);
        Assert.Equal(14, resp.Draft.LabourHeadcount);
        Assert.Contains("C1", resp.Draft.QuantitiesCompleted);

        // Verify persistence in store
        Assert.Single(_store.VoiceTranscripts);
        Assert.Equal("Draft", _store.VoiceTranscripts[0].ReviewState);
        Assert.Equal(_projectId, _store.VoiceTranscripts[0].ProjectId);
    }

    [Fact]
    public async Task Voice_daily_log_in_Sinhala_extracts_structured_draft_and_headcount()
    {
        var transcript = "අද උදෑසන 8:00 ට බිම් මහලේ කොලම් C1 සිට C8 දක්වා කොන්ක්‍රීට් දැමීම අවසන් විය. කම්කරුවන් 14ක් වැඩ කළා. වර්ෂාව නැත.";
        var req = new VoiceDailyLogDraftRequest(
            VoiceTranscript: transcript,
            InputLocale: "සිංහල",
            ConsentRecorded: true);

        var result = await _service.DraftDailyLogFromVoiceAsync(_supervisor, _projectId, req, CancellationToken.None);

        Assert.True(result.Succeeded);
        var resp = result.Value!;
        Assert.Equal("si", resp.DetectedLocale);
        Assert.False(resp.AutoSubmitted);
        Assert.True(resp.HumanReviewRequired);
        Assert.Equal(14, resp.Draft.LabourHeadcount);
    }

    [Fact]
    public async Task Owner_cannot_draft_daily_site_reports_403()
    {
        var req = new VoiceDailyLogDraftRequest(VoiceTranscript: "Some update", InputLocale: "en");
        var result = await _service.DraftDailyLogFromVoiceAsync(_projectOwner, _projectId, req, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("forbidden", result.FailureCode);
    }

    [Fact]
    public async Task Chat_translation_translates_between_Tamil_and_English_without_auto_sending()
    {
        var req = new TranslateChatMessageRequest(
            DraftText: "இன்று காலை கான்கிரீட் போடப்பட்டது",
            TargetLocale: "en");

        var result = await _service.TranslateChatMessageAsync(_contractorPm, _projectId, null, req, CancellationToken.None);

        Assert.True(result.Succeeded);
        var resp = result.Value!;
        Assert.Equal("ta", resp.SourceLocale);
        Assert.Equal("en", resp.TargetLocale);
        Assert.NotEmpty(resp.TranslatedText);
        Assert.False(resp.AutoSent);
        Assert.True(resp.HumanReviewRequired);

        // Verify output recorded
        Assert.Single(_store.GeneratedOutputs);
        Assert.Equal("ChatTranslation", _store.GeneratedOutputs[0].OutputKind);
    }

    [Fact]
    public async Task Chat_formalization_polishes_rough_draft_to_professional_construction_tone()
    {
        var req = new FormalizeChatDraftRequest(
            DraftText: "done pouring 8 columns today 14 guys worked no rain",
            TargetLocale: "en");

        var result = await _service.FormalizeChatDraftAsync(_contractorPm, _projectId, null, req, CancellationToken.None);

        Assert.True(result.Succeeded);
        var resp = result.Value!;
        Assert.NotEmpty(resp.FormalizedText);
        Assert.False(resp.AutoSent);
        Assert.True(resp.HumanReviewRequired);
        Assert.Equal(req.DraftText, resp.OriginalDraft);
    }

    [Fact]
    public async Task Visual_milestone_precheck_returns_four_advisory_checks_and_never_auto_approves()
    {
        var visionService = new TrilingualFieldAndChatAiService(
            _store,
            MockGeminiApiClient.ConfiguredVision(),
            NullLogger<TrilingualFieldAndChatAiService>.Instance);

        var req = new VisualMilestonePrecheckRequest(
            StageHint: "Foundation & Earthworks",
            PhotoAssetIds: new() { "photo_01", "photo_02" });

        var result = await visionService.InspectMilestoneVisualPrecheckAsync(
            _projectOwner, _projectId, "ms-01-foundation", req, CancellationToken.None);

        Assert.True(result.Succeeded);
        var resp = result.Value!;
        Assert.Equal(_projectId, resp.ProjectId);
        Assert.Equal("ms-01-foundation", resp.MilestoneId);
        Assert.False(resp.AutoApproved, "M5-12 invariant: AI visual pre-check must NEVER auto-approve milestones");
        Assert.True(resp.HumanReviewRequired);
        Assert.Contains("Visual photo aid only", resp.Disclaimer);
        Assert.Contains("not structural certification", resp.Disclaimer);
        Assert.Equal(4, resp.CheckItems.Count);
        Assert.Equal(82, resp.ReadinessScore);
        Assert.Contains(_store.JobRuns, j => j.JobKind == FieldAiFeatures.VisualMilestonePrecheck);
    }

    [Fact]
    public async Task Visual_task_precheck_persists_once_and_does_not_rerun_existing_task_analysis()
    {
        var visionService = new TrilingualFieldAndChatAiService(
            _store,
            MockGeminiApiClient.ConfiguredVision(),
            NullLogger<TrilingualFieldAndChatAiService>.Instance);

        var req = new VisualMilestonePrecheckRequest(
            StageHint: "Roof Full Work — Column Rebur",
            PhotoAssetIds: new() { "photo_01" },
            TaskId: "tsk_column_rebur_01");

        var first = await visionService.InspectMilestoneVisualPrecheckAsync(
            _contractorPm, _projectId, "ms-02-roof", req, CancellationToken.None);

        Assert.True(first.Succeeded);
        var firstResp = first.Value!;
        Assert.Single(_store.JobRuns, j => j.SourceEntityId == "tsk_column_rebur_01");
        Assert.Single(_store.GeneratedOutputs, o => o.OutputKind == "TaskVisualPrecheck" && o.SourceEntityId == "tsk_column_rebur_01");

        var secondReq = new VisualMilestonePrecheckRequest(
            StageHint: "Different Hint Should Not Overwrite",
            PhotoAssetIds: new() { "photo_01", "photo_02", "photo_03" },
            TaskId: "tsk_column_rebur_01");

        var second = await visionService.InspectMilestoneVisualPrecheckAsync(
            _contractorPm, _projectId, "ms-02-roof", secondReq, CancellationToken.None);

        Assert.True(second.Succeeded);
        var secondResp = second.Value!;
        Assert.Equal(firstResp.OutputId, secondResp.OutputId);
        Assert.Equal(firstResp.JobId, secondResp.JobId);
        Assert.Equal(firstResp.ReadinessScore, secondResp.ReadinessScore);
        Assert.Equal(firstResp.StageContextAlignment, secondResp.StageContextAlignment);
        Assert.Single(_store.JobRuns, j => j.SourceEntityId == "tsk_column_rebur_01");
        Assert.Single(_store.GeneratedOutputs, o => o.OutputKind == "TaskVisualPrecheck" && o.SourceEntityId == "tsk_column_rebur_01");
    }

    [Fact]
    public async Task Visual_milestone_precheck_fails_closed_when_gemini_is_unconfigured_or_errors()
    {
        var req = new VisualMilestonePrecheckRequest(
            StageHint: "Columns",
            PhotoAssetIds: new() { "photo_01" },
            TaskId: "tsk_fail_closed");

        // Unconfigured Gemini must NOT return hardcoded PASS data
        var unconfiguredResult = await _service.InspectMilestoneVisualPrecheckAsync(
            _contractorPm, _projectId, "ms-02-roof", req, CancellationToken.None);

        Assert.False(unconfiguredResult.Succeeded);
        Assert.Equal("ai-unavailable", unconfiguredResult.FailureCode);
        Assert.Empty(_store.GeneratedOutputs);

        // Failing Gemini API call must fail closed and persist nothing
        var failingGemini = new MockGeminiApiClient(isConfigured: true, responseJson: null, lastError: "Gemini API returned 403 (Forbidden).");
        var failingService = new TrilingualFieldAndChatAiService(
            _store,
            failingGemini,
            NullLogger<TrilingualFieldAndChatAiService>.Instance);

        var failedResult = await failingService.InspectMilestoneVisualPrecheckAsync(
            _contractorPm, _projectId, "ms-02-roof", req, CancellationToken.None);

        Assert.False(failedResult.Succeeded);
        Assert.Equal("ai-provider-failed", failedResult.FailureCode);
        Assert.Contains("403", failedResult.ErrorMessage);
        Assert.Empty(_store.GeneratedOutputs);
    }

    [Fact]
    public async Task Visual_milestone_precheck_rejects_unauthorized_role()
    {
        var unauthorized = new ActorContext(Guid.NewGuid(), (ActorRole)99, null, Array.Empty<Guid>(), false);
        var req = new VisualMilestonePrecheckRequest();

        var result = await _service.InspectMilestoneVisualPrecheckAsync(
            unauthorized, _projectId, "ms-01-foundation", req, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("forbidden", result.FailureCode);
    }

    private sealed class InMemoryTrilingualAiStore : ITrilingualAiStore
    {
        private readonly Dictionary<string, Project> _projects = new();
        private readonly Dictionary<Guid, string> _chatMessages = new();
        public readonly List<AiVoiceTranscript> VoiceTranscripts = new();
        public readonly List<AiGeneratedOutput> GeneratedOutputs = new();
        public readonly List<AiJobRun> JobRuns = new();

        public void SeedProject(Project p) => _projects[p.Id] = p;

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(_projects.GetValueOrDefault(projectId));

        public Task<string?> FindChatMessageBodyAsync(Guid messageId, CancellationToken cancellationToken) =>
            Task.FromResult(_chatMessages.GetValueOrDefault(messageId));

        public Task<MilestoneEvidenceSummary?> FindMilestoneEvidenceAsync(string projectId, string milestoneId, bool publishedOnly, CancellationToken cancellationToken)
        {
            return Task.FromResult<MilestoneEvidenceSummary?>(new MilestoneEvidenceSummary(
                MilestoneId: milestoneId,
                MilestoneTitle: "Foundation & Earthworks",
                StagePhase: "Substructure",
                PhotoCount: 3,
                PhotoAssetIds: new[] { "asset_photo_01", "asset_photo_02", "asset_photo_03" }));
        }

        public Task<IReadOnlyList<GeminiInlineMedia>> ResolveEvidenceImagesAsync(string projectId, IReadOnlyList<string> photoRefs, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<GeminiInlineMedia>>(
                photoRefs
                    .Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(_ => new GeminiInlineMedia("image/png", "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="))
                    .ToList());

        public Task<VisualMilestonePrecheckResponse?> FindSavedTaskVisualPrecheckAsync(string projectId, string taskId, CancellationToken cancellationToken)
        {
            var existing = GeneratedOutputs.FirstOrDefault(o =>
                o.ProjectId == projectId && o.OutputKind == "TaskVisualPrecheck" && o.SourceEntityId == taskId);
            if (existing is null) return Task.FromResult<VisualMilestonePrecheckResponse?>(null);

            using var doc = System.Text.Json.JsonDocument.Parse(existing.OutputJson);
            var root = doc.RootElement;
            var checks = new List<VisualCheckPointDto>();
            foreach (var item in root.GetProperty("checkItems").EnumerateArray())
            {
                checks.Add(new VisualCheckPointDto(
                    item.GetProperty("Category").GetString() ?? string.Empty,
                    item.GetProperty("Observation").GetString() ?? string.Empty,
                    item.GetProperty("Passed").GetBoolean()));
            }
            return Task.FromResult<VisualMilestonePrecheckResponse?>(new VisualMilestonePrecheckResponse(
                existing.JobId,
                existing.Id,
                projectId,
                root.GetProperty("milestoneId").GetString() ?? string.Empty,
                root.GetProperty("readinessScore").GetInt32(),
                root.GetProperty("summaryText").GetString() ?? string.Empty,
                root.GetProperty("stageContextAlignment").GetString() ?? string.Empty,
                checks,
                root.GetProperty("disclaimer").GetString() ?? string.Empty,
                existing.ReviewRequired,
                false,
                existing.CreatedAt));
        }

        public Task SaveVoiceTranscriptAsync(AiJobRun job, AiVoiceTranscript transcript, CancellationToken cancellationToken)
        {
            JobRuns.Add(job);
            VoiceTranscripts.Add(transcript);
            return Task.CompletedTask;
        }

        public Task SaveGeneratedOutputAsync(AiJobRun job, AiGeneratedOutput output, CancellationToken cancellationToken)
        {
            JobRuns.Add(job);
            GeneratedOutputs.Add(output);
            return Task.CompletedTask;
        }
    }

    private sealed class MockGeminiApiClient(
        bool isConfigured = false,
        string? responseJson = null,
        string? lastError = null) : IGeminiApiClient
    {
        public bool IsConfigured => isConfigured;

        public string ModelId => "gemini-2.5-flash";

        public string? LastErrorMessage => lastError;

        public static MockGeminiApiClient ConfiguredVision() => new(
            isConfigured: true,
            responseJson: """
            {
              "readinessScore": 82,
              "stageContextAlignment": "Foundation reinforcement steel and excavation formwork match expected stage.",
              "summary": "Reinforcement steel tying and trench formwork are clearly visible with adequate lighting.",
              "checkItems": [
                { "category": "Site & Stage Authenticity", "observation": "Image matches structural foundation stage.", "passed": true },
                { "category": "Workmanship & Structural Detail", "observation": "Rebar bars tied at uniform grid spacing.", "passed": true },
                { "category": "Photographic Clarity", "observation": "Good contrast and resolution.", "passed": true },
                { "category": "Site Safety & Housekeeping", "observation": "Edge barricades partially obscured.", "passed": false }
              ]
            }
            """);

        public Task<string?> GenerateContentAsync(
            string prompt,
            string? systemInstruction = null,
            string? audioBase64 = null,
            string? audioMimeType = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(responseJson);

        public Task<string?> GenerateContentAsync(
            string prompt,
            string? systemInstruction,
            string? audioBase64,
            string? audioMimeType,
            IReadOnlyList<GeminiInlineMedia>? mediaAttachments,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(responseJson);
    }
}
