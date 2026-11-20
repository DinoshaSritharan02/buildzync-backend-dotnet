namespace BuildZync.Domain.Modules.Administration;

public class AiVoiceTranscript
{
    public required string Id { get; set; }

    public required string JobId { get; set; }

    public required string OrgId { get; set; }

    public required string ProjectId { get; set; }

    public required string SpeakerUserId { get; set; }

    public string? AudioFileId { get; set; }

    public string? DraftDailyReportId { get; set; }

    public string? InputLocale { get; set; }

    public string? DetectedLocale { get; set; }

    public required string RawTranscript { get; set; }

    public string? CorrectedTranscript { get; set; }

    public string StructuredReportDraftJson { get; set; } = "{}";

    public string ReviewState { get; set; } = "Draft";

    public DateTimeOffset? ConsentRecordedAt { get; set; }

    public DateTimeOffset? SupervisorConfirmedAt { get; set; }

    public DateTimeOffset? AudioRetentionUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
