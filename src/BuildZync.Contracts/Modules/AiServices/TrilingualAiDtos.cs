using System.Text.Json.Serialization;

namespace BuildZync.Contracts.Modules.AiServices;

public sealed record VoiceDailyLogDraftRequest(
    string? AudioFileId = null,
    string? AudioBase64 = null,
    string? AudioMimeType = null,
    string? VoiceTranscript = null,
    string? SpokenText = null,
    string? InputLocale = null,
    string? ReportDate = null,
    bool ConsentRecorded = true);

public sealed record DailyReportDraftContentDto(
    string WorkSummary,
    string QuantitiesCompleted,
    string WeatherCondition,
    int LabourHeadcount,
    string? MachineryOnSite = null,
    string? DeliveriesReceived = null,
    string? DelaysOrStoppages = null,
    string? SafetyIncidents = null,
    string? CrewSummary = null,
    string? MaterialsMentioned = null,
    string? OriginalTranscript = null);

public sealed record VoiceDailyLogDraftResponse(
    string TranscriptId,
    string JobId,
    string ProjectId,
    string DetectedLocale,
    string RawTranscript,
    DailyReportDraftContentDto Draft,
    string ReviewState,
    bool HumanReviewRequired,
    bool AutoSubmitted,
    DateTimeOffset CreatedAt);

public sealed record TranslateChatMessageRequest(
    string? MessageId = null,
    string? DraftText = null,
    string? Text = null,
    string TargetLocale = "en",
    string? SourceLocale = null);

public sealed record TranslateChatMessageResponse(
    string JobId,
    string OutputId,
    string ProjectId,
    string TranslatedText,
    string OriginalText,
    string SourceLocale,
    string TargetLocale,
    string ReviewState,
    bool HumanReviewRequired,
    bool AutoSent,
    DateTimeOffset CreatedAt);

public sealed record FormalizeChatDraftRequest(
    string DraftText,
    string? TargetLocale = "en",
    string? Tone = "ProfessionalConstruction");

public sealed record FormalizeChatDraftResponse(
    string JobId,
    string OutputId,
    string ProjectId,
    string FormalizedText,
    string OriginalDraft,
    string TargetLocale,
    string ReviewState,
    bool HumanReviewRequired,
    bool AutoSent,
    DateTimeOffset CreatedAt);

public sealed record VisualMilestonePrecheckRequest(
    string? StageHint = null,
    List<string>? PhotoAssetIds = null,
    string? TaskId = null);

public sealed record VisualCheckPointDto(
    string Category,
    string Observation,
    bool Passed);

public sealed record VisualMilestonePrecheckResponse(
    string JobId,
    string OutputId,
    string ProjectId,
    string MilestoneId,
    int ReadinessScore,
    string Summary,
    string StageContextAlignment,
    IReadOnlyList<VisualCheckPointDto> CheckItems,
    string Disclaimer,
    bool HumanReviewRequired,
    bool AutoApproved,
    DateTimeOffset CreatedAt);
