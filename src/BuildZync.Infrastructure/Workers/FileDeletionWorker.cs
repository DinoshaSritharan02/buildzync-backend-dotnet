using BuildZync.Application.Abstractions;
using BuildZync.Domain.Modules.Administration;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Workers;

/// <summary>
/// Processes queued <see cref="FileDeletionJob"/> records against private object storage (R2 / LocalDev)
/// and marks unreferenced purged assets cleanly instead of faking deletions inline.
/// </summary>
public sealed class FileDeletionWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<FileDeletionWorker> logger) : BackgroundService
{
    public const int MaxAttempts = 5;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ProcessPendingJobsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "File deletion worker sweep encountered an error; will retry.");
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

    internal async Task<int> ProcessPendingJobsAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<BuildZyncDbContext>();
        var storage = scope.ServiceProvider.GetService<IObjectStorageService>();
        if (db is null || storage is null)
        {
            return 0;
        }

        var jobs = await db.Set<FileDeletionJob>()
            .Where(j => (j.Status == "Queued" || j.Status == "Pending") && j.AttemptCount < MaxAttempts)
            .OrderBy(j => j.QueuedAt)
            .Take(20)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (jobs.Count == 0)
        {
            return 0;
        }

        var assetIds = jobs.Select(j => j.FileAssetId).Distinct(StringComparer.Ordinal).ToArray();
        var assets = await db.Set<FileAsset>()
            .Where(a => assetIds.Contains(a.Id))
            .ToDictionaryAsync(a => a.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var completed = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var job in jobs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!assets.TryGetValue(job.FileAssetId, out var asset))
            {
                job.Status = "Completed";
                job.CompletedAt = now;
                completed++;
                continue;
            }

            try
            {
                var sharedKeyInUse = await db.Set<FileAsset>().AsNoTracking()
                    .AnyAsync(
                        a => a.Id != asset.Id
                             && a.ObjectKey == asset.ObjectKey
                             && a.StorageState != "Purged"
                             && a.StorageState != "Deleted",
                        cancellationToken)
                    .ConfigureAwait(false);

                if (!sharedKeyInUse && !string.IsNullOrWhiteSpace(asset.ObjectKey))
                {
                    await storage.DeleteObjectAsync(asset.ObjectKey, cancellationToken).ConfigureAwait(false);
                }

                asset.StorageState = "Purged";
                job.Status = "Completed";
                job.CompletedAt = now;
                job.LastErrorCode = null;
                completed++;
            }
            catch (Exception ex)
            {
                job.AttemptCount += 1;
                job.LastErrorCode = ex.GetType().Name;
                if (job.AttemptCount >= MaxAttempts)
                {
                    job.Status = "Failed";
                }

                logger.LogWarning(ex, "Failed executing file deletion job {JobId} for asset {AssetId}.", job.Id, job.FileAssetId);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return completed;
    }
}
