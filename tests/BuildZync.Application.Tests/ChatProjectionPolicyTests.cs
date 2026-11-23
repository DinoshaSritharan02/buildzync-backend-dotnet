using BuildZync.Application.Features.Communications;
using BuildZync.Domain.Modules.Communications;

namespace BuildZync.Application.Tests;

/// <summary>M6-16 — ordered chat projections.</summary>
public class ChatProjectionPolicyTests
{
    private readonly ChatProjectionPolicy _policy = new();

    [Fact]
    public void ProjectOrdered_Sorts_By_Sequence()
    {
        var projectId = Guid.Parse("11111111-1111-4111-8111-111111111111");
        var threadId = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb");
        var m2 = Msg(threadId, projectId, 2, "second");
        var m1 = Msg(threadId, projectId, 1, "first");

        var dto = _policy.ProjectOrdered([m2, m1]);
        Assert.Equal(new[] { 1, 2 }, dto.Select(d => d.SequenceNo).ToArray());
        Assert.Equal("first", dto[0].BodyText);
    }

    private static ProjectChatMessage Msg(Guid threadId, Guid projectId, int seq, string body) =>
        new(
            Guid.NewGuid(), threadId, projectId, Guid.NewGuid(), body,
            "en", null, null, null, seq, 1,
            DateTimeOffset.Parse("2026-11-19T12:00:00Z").AddMinutes(seq));
}
