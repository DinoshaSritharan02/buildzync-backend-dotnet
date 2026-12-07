using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Persistence.AgreementLifecycle;

public interface IActivationOutboxSignal
{
    void SignalActivationQueued();

    Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken);
}

public sealed class ActivationOutboxSignal : IActivationOutboxSignal
{
    private readonly SemaphoreSlim _semaphore = new(0, 1);

    public void SignalActivationQueued()
    {
        if (_semaphore.CurrentCount == 0)
        {
            try
            {
                _semaphore.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled for the next sweep.
            }
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) =>
        _semaphore.WaitAsync(timeout, cancellationToken);
}

/// <summary>
/// Periodically dispatches unconsumed project activation outbox events so dual-signed projects
/// emit notifications and reconcile any missing execution baselines reliably in running API hosts.
/// </summary>
public sealed class ProjectActivationOutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<ProjectActivationOutboxDispatcher> logger,
    IActivationOutboxSignal? signal = null) : BackgroundService
{
    public const int MaxDeliveryAttempts = 5;
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SignalDebounceDelay = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(60);

    private readonly IActivationOutboxSignal _signal = signal ?? new ActivationOutboxSignal();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(InitialDelay, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchPendingBatchAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Activation outbox sweep encountered an error; will retry next cycle.");
            }

            try
            {
                var wokenBySignal = await _signal.WaitAsync(SweepInterval, stoppingToken).ConfigureAwait(false);
                if (wokenBySignal)
                {
                    await Task.Delay(SignalDebounceDelay, stoppingToken).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task DispatchPendingBatchAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<BuildZyncDbContext>();
        var lifecycle = scope.ServiceProvider.GetService<EfAgreementLifecycleService>();
        if (db is null || lifecycle is null)
        {
            return;
        }

        var pendingEventIds = await db.Set<ProjectActivationOutboxEvent>()
            .AsNoTracking()
            .Where(e => e.PublishedAt == null && e.DeliveryAttempts < MaxDeliveryAttempts)
            .OrderBy(e => e.OccurredAt)
            .Take(20)
            .Select(e => e.EventId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        foreach (var eventId in pendingEventIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var result = await lifecycle.TryConsumeActivationEventAsync(eventId, cancellationToken).ConfigureAwait(false);
            if (!result.Accepted)
            {
                await lifecycle.RecordDispatcherFailureAsync(eventId, cancellationToken).ConfigureAwait(false);
                logger.LogWarning("Failed to consume activation outbox event {EventId}: {Reason}", eventId, result.Message);
            }
        }
    }
}
