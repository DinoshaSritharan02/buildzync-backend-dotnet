using BuildZync.Domain.Modules.Tender;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Persistence.AgreementLifecycle;

/// <summary>
/// Periodically dispatches unconsumed project activation outbox events so dual-signed projects
/// initialize active execution baselines and notifications reliably in running API hosts.
/// </summary>
public sealed class ProjectActivationOutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<ProjectActivationOutboxDispatcher> logger) : BackgroundService
{
    private const int MaxDeliveryAttempts = 5;
    private static readonly TimeSpan InitialDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SignalDebounceDelay = TimeSpan.FromMilliseconds(2500);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(60);
    private static readonly SemaphoreSlim WakeupSignal = new(0, 1);

    /// <summary>
    /// Wakes the outbox dispatcher shortly after a dual-confirmed activation commits.
    /// </summary>
    public static void SignalActivationQueued()
    {
        if (WakeupSignal.CurrentCount == 0)
        {
            try
            {
                WakeupSignal.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signaled for the next sweep.
            }
        }
    }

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
                var wokenBySignal = await WakeupSignal.WaitAsync(SweepInterval, stoppingToken).ConfigureAwait(false);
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
                logger.LogWarning("Failed to consume activation outbox event {EventId}: {Reason}", eventId, result.Message);
            }
        }
    }
}
