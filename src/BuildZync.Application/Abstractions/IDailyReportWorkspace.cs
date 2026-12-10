using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.Abstractions;

/// <summary>Daily report store port for Active Project HTTP (synthetic fixture or later persistence).</summary>
public interface IDailyReportWorkspace
{
    Task<IReadOnlyList<DailySiteReport>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<DailySiteReport?> GetByIdAsync(
        Guid projectId,
        Guid reportId,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    Task<DailySiteReport?> GetByDateAsync(
        Guid projectId,
        DateOnly reportDate,
        ActorContext actor,
        CancellationToken cancellationToken = default);

    void Save(DailySiteReport report);
}
