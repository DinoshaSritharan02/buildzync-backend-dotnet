using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Workers;

/// <summary>
/// Periodically purges expired tenders and un-awarded invitations whose deadlines have elapsed.
/// </summary>
public sealed class ExpiredTenderCleanupWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<ExpiredTenderCleanupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4), stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = scopeFactory.CreateScope();
                var cleanup = scope.ServiceProvider.GetService<ExpiredTenderCleanupService>();
                if (cleanup is not null)
                {
                    var purged = await cleanup.PurgeExpiredTendersAsync(cancellationToken: stoppingToken)
                        .ConfigureAwait(false);
                    if (purged > 0)
                    {
                        logger.LogInformation("Purged {Count} expired tender records.", purged);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Expired tender cleanup sweep encountered an error; will retry.");
            }

            try
            {
                await Task.Delay(PollInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }
}
