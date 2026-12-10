using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Workers;

/// <summary>
/// Auto-Expiry Rule: When a contractor's CIDA certificate expires, automatically downgrade
/// their trust badge from CidaVerified to BusinessVerified while keeping them active and discoverable.
/// </summary>
public sealed class CidaExpiryDowngradeService(BuildZyncDbContext db)
{
    public async Task<int> DowngradeExpiredCidaBadgesAsync(DateOnly? asOfOverride = null, CancellationToken cancellationToken = default)
    {
        var today = asOfOverride ?? DateOnly.FromDateTime(DateTime.UtcNow);
        var expiredOrgs = await db.Organisations
            .Where(o => o.VerificationTier == ContractorVerificationTiers.CidaVerified
                && ((o.CidaExpiresAt != null && o.CidaExpiresAt < today)
                    || (o.CidaExpiresAt == null && o.VerificationExpiresAt != null && o.VerificationExpiresAt < today)))
            .ToListAsync(cancellationToken);

        if (expiredOrgs.Count == 0)
        {
            return 0;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var org in expiredOrgs)
        {
            var expiredOn = (org.CidaExpiresAt ?? org.VerificationExpiresAt)?.ToString("yyyy-MM-dd") ?? today.ToString("yyyy-MM-dd");
            org.VerificationTier = ContractorVerificationTiers.BusinessVerified;
            org.VerifiedScopeLabel = ContractorVerificationTiers.DefaultScopeLabel(ContractorVerificationTiers.BusinessVerified);

            db.Set<AuditLogEvent>().Add(new AuditLogEvent
            {
                Id = "aud_" + Guid.NewGuid().ToString("N"),
                EntityType = "Organisation",
                EntityId = org.Id,
                ActionType = "CidaCertificateAutoDowngraded",
                ActorUserId = null,
                ActorRole = "System",
                ActorOrgId = org.Id,
                Summary = $"CIDA certificate expired on {expiredOn}; badge automatically downgraded from CIDA Verified to Business Verified.",
                OccurredAt = now,
                RequestId = "worker-cida-expiry"
            });
        }

        await db.SaveChangesAsync(cancellationToken);
        return expiredOrgs.Count;
    }
}

public sealed class CidaExpiryDowngradeWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<CidaExpiryDowngradeWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromHours(6);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(12), stoppingToken).ConfigureAwait(false);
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
                var service = scope.ServiceProvider.GetService<CidaExpiryDowngradeService>();
                if (service is not null)
                {
                    var downgraded = await service.DowngradeExpiredCidaBadgesAsync(cancellationToken: stoppingToken)
                        .ConfigureAwait(false);
                    if (downgraded > 0)
                    {
                        logger.LogInformation("Auto-downgraded {Count} expired CIDA Verified organisations to Business Verified.", downgraded);
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "CIDA expiry downgrade sweep encountered an error; will retry.");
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
