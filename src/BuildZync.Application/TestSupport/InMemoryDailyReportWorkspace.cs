using System.Collections.Concurrent;
using BuildZync.Application.Abstractions;
using BuildZync.Domain.Common;
using BuildZync.Domain.Modules.FieldOperations;

namespace BuildZync.Application.TestSupport;

/// <summary>Process-local daily report workspace for synthetic HTTP tests.</summary>
public sealed class InMemoryDailyReportWorkspace : IDailyReportWorkspace
{
    private readonly ConcurrentDictionary<Guid, DailySiteReport> _reports;

    public InMemoryDailyReportWorkspace()
        : this(SyntheticDailyReportFixture.SeedReports)
    {
    }

    public InMemoryDailyReportWorkspace(IEnumerable<DailySiteReport> seed)
    {
        _reports = new ConcurrentDictionary<Guid, DailySiteReport>(
            seed.ToDictionary(r => r.Id));
    }

    public Task<IReadOnlyList<DailySiteReport>> ListAsync(
        Guid projectId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<IReadOnlyList<DailySiteReport>>([]);

        IReadOnlyList<DailySiteReport> list = _reports.Values
            .Where(r => r.ProjectId == projectId)
            .OrderBy(r => r.ReportDate)
            .ToList();
        return Task.FromResult(list);
    }

    public Task<DailySiteReport?> GetByIdAsync(
        Guid projectId,
        Guid reportId,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<DailySiteReport?>(null);

        if (!_reports.TryGetValue(reportId, out var report) || report.ProjectId != projectId)
            return Task.FromResult<DailySiteReport?>(null);

        return Task.FromResult<DailySiteReport?>(report);
    }

    public Task<DailySiteReport?> GetByDateAsync(
        Guid projectId,
        DateOnly reportDate,
        ActorContext actor,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!actor.IsAssignedTo(projectId))
            return Task.FromResult<DailySiteReport?>(null);

        var report = _reports.Values.FirstOrDefault(r =>
            r.ProjectId == projectId && r.ReportDate == reportDate);
        return Task.FromResult(report);
    }

    public void Save(DailySiteReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        _reports[report.Id] = report;
    }
}
