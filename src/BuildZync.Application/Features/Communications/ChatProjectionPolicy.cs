using BuildZync.Contracts.Modules.Communications;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Application.Features.Communications;

/// <summary>M6-16 ordered chat message projections.</summary>
public sealed class ChatProjectionPolicy
{
    public ChatMessageSummaryDto Project(ProjectChatMessage message) =>
        new(
            message.Id,
            message.ThreadId,
            message.ProjectId,
            message.SenderUserId,
            message.BodyText,
            message.SequenceNo,
            message.RevisionNo,
            message.RevisesMessageId,
            message.SentAt);

    public IReadOnlyList<ChatMessageSummaryDto> ProjectOrdered(IEnumerable<ProjectChatMessage> messages) =>
        ProjectChatService.OrderMessages(messages).Select(Project).ToList();
}
