using BuildZync.Contracts.Modules.ActiveProject;
using BuildZync.Domain.Common;

namespace BuildZync.Application.Abstractions;

/// <summary>
/// Service-level Active Project read port for Dev2 unit tests and later API adapters.
/// </summary>
public interface IActiveProjectReadClient
{
    Task<ActiveProjectSnapshotDto?> GetSnapshotAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);
}
