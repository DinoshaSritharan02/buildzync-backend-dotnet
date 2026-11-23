using BuildZync.Domain.Common;

namespace BuildZync.Domain.Modules.Communications;

/// <summary>Authorised participant on a project chat thread (M6-16).</summary>
public sealed record ChatThreadMembership(
    Guid ThreadId,
    Guid ProjectId,
    Guid UserId,
    ActorRole Role,
    DateTimeOffset JoinedAt);
