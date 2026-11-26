using BuildZync.Domain.Common;

namespace BuildZync.Application.Abstractions;

/// <summary>
/// Builds <see cref="ActorContext"/> from the trusted synthetic fixture directory only.
/// Not a production authentication principal — disabled unless synthetic fixtures are enabled.
/// </summary>
public interface ISyntheticActorContextFactory
{
    bool IsEnabled { get; }

    bool TryCreate(Guid userId, out ActorContext? actor);
}
