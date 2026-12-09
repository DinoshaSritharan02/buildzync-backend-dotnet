using BuildZync.Infrastructure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Workers;

/// <summary>
/// Periodically deactivates and anonymizes user accounts that have had zero login or session activity
/// for at least the configured inactivity window (default: 180 days / ~6 months).
/// </summary>
public sealed class InactiveAccountCleanupWorker(
    IServiceScopeFactory scopeFactory,
    IConfiguration configuration,
    ILogger<InactiveAccountCleanupWorker> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan SweepInterval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var enabled = !bool.TryParse(configuration["BuildZync:AccountLifecycle:AutoDeleteEnabled"], out var parsedEnabled)
            || parsedEnabled;
        if (!enabled)
        {
            return;
        }

        try
        {
            await Task.Delay(StartupDelay, stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunSweepOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Inactive account cleanup sweep failed; will retry on next schedule.");
            }

            try
            {
                await Task.Delay(SweepInterval, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    internal async Task<AccountPurgeResult> RunSweepOnceAsync(CancellationToken cancellationToken)
    {
        var configuredDays = int.TryParse(configuration["BuildZync:AccountLifecycle:InactiveDeleteDays"], out var parsedDays)
            ? Math.Max(1, parsedDays)
            : AccountLifecycleService.DefaultInactiveDeleteDays;

        using var scope = scopeFactory.CreateScope();
        var lifecycle = scope.ServiceProvider.GetService<AccountLifecycleService>();
        if (lifecycle is null)
        {
            return new AccountPurgeResult(0, 0, 0);
        }

        var result = await lifecycle
            .PurgeInactiveAccountsAsync(configuredDays, DateTimeOffset.UtcNow, cancellationToken)
            .ConfigureAwait(false);

        if (result.DeletedCount > 0 || result.SkippedActiveProjectCount > 0)
        {
            logger.LogInformation(
                "Inactive account sweep ({Days}d threshold): Deleted={Deleted}, SkippedActiveProjects={Skipped}.",
                configuredDays,
                result.DeletedCount,
                result.SkippedActiveProjectCount);
        }

        return result;
    }
}
