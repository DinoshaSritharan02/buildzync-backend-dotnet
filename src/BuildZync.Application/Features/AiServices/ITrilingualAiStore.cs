using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Projects;

namespace BuildZync.Application.Features.AiServices;

public sealed record MilestoneEvidenceSummary(
    string MilestoneId,
    string MilestoneTitle,
    string StagePhase,
    int PhotoCount,
    IReadOnlyList<string> PhotoAssetIds);

public interface ITrilingualAiStore
{
    Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken);

    Task<string?> FindChatMessageBodyAsync(string messageId, CancellationToken cancellationToken);

    Task<string?> FindChatMessageBodyByIdAsync(string messageId, CancellationToken cancellationToken) =>
        Guid.TryParse(messageId, out var messageGuid)
            ? FindChatMessageBodyAsync(messageGuid, cancellationToken)
            : Task.FromResult<string?>(null);

    Task<MilestoneEvidenceSummary?> FindMilestoneEvidenceAsync(string projectId, string milestoneId, bool publishedOnly, CancellationToken cancellationToken);

    Task SaveVoiceTranscriptAsync(AiJobRun job, AiVoiceTranscript transcript, CancellationToken cancellationToken);

    Task SaveGeneratedOutputAsync(AiJobRun job, AiGeneratedOutput output, CancellationToken cancellationToken);
}
