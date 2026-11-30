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
        var req = new VisualMilestonePrecheckRequest(
            StageHint: "Foundation & Earthworks",
            PhotoAssetIds: new() { "photo_01", "photo_02" });

        var result = await _service.InspectMilestoneVisualPrecheckAsync(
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
        Assert.True(resp.ReadinessScore > 0);
        Assert.Contains(_store.JobRuns, j => j.JobKind == M5AiFeatures.VisualMilestonePrecheck);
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
        private readonly Dictionary<string, string> _chatMessages = new();
        public readonly List<AiVoiceTranscript> VoiceTranscripts = new();
        public readonly List<AiGeneratedOutput> GeneratedOutputs = new();
        public readonly List<AiJobRun> JobRuns = new();

        public void SeedProject(Project p) => _projects[p.Id] = p;

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(_projects.GetValueOrDefault(projectId));

        public Task<string?> FindChatMessageBodyAsync(string messageId, CancellationToken cancellationToken) =>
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

    private sealed class MockGeminiApiClient : IGeminiApiClient
    {
        public bool IsConfigured => false;

        public string ModelId => "gemini-1.5-flash";

        public Task<string?> GenerateContentAsync(
            string prompt,
            string? systemInstruction = null,
            string? audioBase64 = null,
            string? audioMimeType = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);
    }
}
