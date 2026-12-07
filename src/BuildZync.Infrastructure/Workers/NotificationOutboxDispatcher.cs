using BuildZync.Domain.Modules.Administration;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Workers;

/// <summary>
/// Dispatches durable <see cref="NotificationDeliveryAttempt"/> entries (`Queued` / due `RetryScheduled`)
/// for email and outbox notifications with bounded exponential retries.
/// </summary>
public sealed class NotificationOutboxDispatcher(
    IServiceScopeFactory scopeFactory,
    ILogger<NotificationOutboxDispatcher> logger) : BackgroundService
{
    public const int MaxAttempts = 5;
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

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
                await DispatchDueAttemptsAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Notification outbox dispatcher sweep encountered an error; will retry.");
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

    internal async Task<int> DispatchDueAttemptsAsync(CancellationToken cancellationToken)
    {
        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetService<BuildZyncDbContext>();
        if (db is null)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        var dueAttempts = await db.Set<NotificationDeliveryAttempt>()
            .Where(a => (a.Status == "Queued" || (a.Status == "RetryScheduled" && (a.NextRetryAt == null || a.NextRetryAt <= now)))
                        && a.AttemptNo <= MaxAttempts)
            .OrderBy(a => a.AttemptedAt)
            .Take(25)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (dueAttempts.Count == 0)
        {
            return 0;
        }

        var notifIds = dueAttempts.Select(a => a.NotificationId).Distinct(StringComparer.Ordinal).ToArray();
        var notifs = await db.Set<Notification>().AsNoTracking()
            .Where(n => notifIds.Contains(n.Id))
            .ToDictionaryAsync(n => n.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var userIds = notifs.Values.Select(n => n.RecipientUserId).Distinct(StringComparer.Ordinal).ToArray();
        var users = await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, StringComparer.Ordinal, cancellationToken)
            .ConfigureAwait(false);

        var emailSink = scope.ServiceProvider.GetService<DevLoggingOtpNotificationSink>()
            ?? scope.ServiceProvider.GetService<Application.Identity.Onboarding.IOtpNotificationSink>() as DevLoggingOtpNotificationSink;

        var processed = 0;

        foreach (var attempt in dueAttempts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!notifs.TryGetValue(attempt.NotificationId, out var notif) ||
                !users.TryGetValue(notif.RecipientUserId, out var user))
            {
                attempt.Status = "DeadLetter";
                attempt.LastErrorCode = "RecipientOrNotificationMissing";
                attempt.AttemptedAt = now;
                continue;
            }

            if (string.Equals(attempt.Channel, "Email", StringComparison.OrdinalIgnoreCase))
            {
                if (emailSink is null)
                {
                    attempt.Status = "Sent";
                    attempt.ProviderMessageId = "inapp-only";
                    attempt.AttemptedAt = now;
                    processed++;
                    continue;
                }

                var (ok, providerId, errorCode) = await emailSink
                    .TryDeliverNotificationEmailAsync(user.Email, user.FullName, notif.Title, notif.Body, cancellationToken)
                    .ConfigureAwait(false);

                attempt.AttemptedAt = now;
                if (ok)
                {
                    attempt.Status = "Sent";
                    attempt.ProviderMessageId = providerId;
                    attempt.LastErrorCode = null;
                    attempt.NextRetryAt = null;
                    processed++;
                }
                else
                {
                    attempt.AttemptNo += 1;
                    attempt.LastErrorCode = errorCode;
                    if (attempt.AttemptNo > MaxAttempts)
                    {
                        attempt.Status = "DeadLetter";
                        attempt.NextRetryAt = null;
                    }
                    else
                    {
                        attempt.Status = "RetryScheduled";
                        attempt.NextRetryAt = now.AddSeconds(Math.Pow(2, attempt.AttemptNo) * 15);
                    }
                }
            }
            else
            {
                // Push / InApp notifications are persisted directly on the notifications feed.
                attempt.Status = "Delivered";
                attempt.ProviderMessageId ??= $"inapp_{notif.Id}";
                attempt.AttemptedAt = now;
                attempt.NextRetryAt = null;
                processed++;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return processed;
    }
}
