using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.Identity;
using BuildZync.Application.Abstractions;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Api.Endpoints.Shared;

public sealed record AndroidAbiReleaseArtifact(
    string ApkObjectKey,
    string ApkFileName,
    long ApkSizeBytes,
    string? Sha256,
    int? VersionCode = null);

public sealed record AndroidReleaseManifest(
    int VersionCode,
    string VersionName,
    string ApkObjectKey,
    string ApkFileName,
    long ApkSizeBytes,
    string? Sha256,
    string? ReleaseNotes,
    bool Mandatory,
    DateTimeOffset PublishedAtUtc,
    Dictionary<string, AndroidAbiReleaseArtifact>? Abis = null);

/// <summary>
/// Public mobile release manifest endpoint (backed by Cloudflare R2) and
/// Layer 3 Brevo bounce webhook handler for pending registration emails.
/// </summary>
public static class MobileReleaseAndWebhookEndpoints
{
    public const string AndroidLatestManifestKey = "releases/android/latest.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> BounceEvents = new(StringComparer.OrdinalIgnoreCase)
    {
        "hard_bounce",
        "invalid_email",
        "blocked"
    };

    public static IEndpointRouteBuilder MapMobileReleaseAndWebhookEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/v1/public/mobile-release/android", GetLatestAndroidRelease)
            .AllowAnonymous()
            .WithTags("Platform Health")
            .WithName("GetLatestAndroidMobileRelease")
            .WithSummary("Returns latest Owner Android APK metadata and presigned R2 download URL")
            .RequireCors("BuildZyncSessionBrowser");

        endpoints.MapPost("/v1/webhooks/brevo", HandleBrevoWebhook)
            .AllowAnonymous()
            .WithTags("Platform Health")
            .WithName("HandleBrevoEmailWebhook")
            .WithSummary("Handles Brevo bounce webhooks to invalidate bounced pending registrations");

        return endpoints;
    }

    private static async Task<IResult> GetLatestAndroidRelease(
        HttpContext http,
        IObjectStorageService storage,
        CancellationToken ct)
    {
        SessionEndpoints.NoStore(http.Response);

        var bytes = await storage.TryReadBytesAsync(AndroidLatestManifestKey, ct);
        if (bytes is null || bytes.Length == 0)
        {
            return Results.Ok(new { available = false, platform = "android" });
        }

        AndroidReleaseManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<AndroidReleaseManifest>(bytes, JsonOptions);
        }
        catch (JsonException)
        {
            return Results.Ok(new { available = false, platform = "android" });
        }

        if (manifest is null
            || manifest.VersionCode <= 0
            || string.IsNullOrWhiteSpace(manifest.VersionName)
            || string.IsNullOrWhiteSpace(manifest.ApkObjectKey)
            || !manifest.ApkObjectKey.StartsWith("releases/android/", StringComparison.Ordinal))
        {
            return Results.Ok(new { available = false, platform = "android" });
        }

        var requestedAbi = http.Request.Query["abi"].FirstOrDefault()?.Trim();
        var selectedAbi = "universal";
        var versionCode = manifest.VersionCode;
        var objectKey = manifest.ApkObjectKey;
        var fileName = string.IsNullOrWhiteSpace(manifest.ApkFileName)
            ? $"buildzync-owner-v{manifest.VersionName}.apk"
            : manifest.ApkFileName.Trim();
        var sizeBytes = manifest.ApkSizeBytes;
        var sha256 = manifest.Sha256;

        if (!string.IsNullOrWhiteSpace(requestedAbi) && manifest.Abis is { Count: > 0 })
        {
            var matched = manifest.Abis.FirstOrDefault(kv =>
                string.Equals(kv.Key, requestedAbi, StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(matched.Key)
                && matched.Value is not null
                && !string.IsNullOrWhiteSpace(matched.Value.ApkObjectKey)
                && matched.Value.ApkObjectKey.StartsWith("releases/android/", StringComparison.Ordinal))
            {
                selectedAbi = matched.Key;
                versionCode = matched.Value.VersionCode ?? manifest.VersionCode;
                objectKey = matched.Value.ApkObjectKey;
                fileName = string.IsNullOrWhiteSpace(matched.Value.ApkFileName)
                    ? $"buildzync-owner-v{manifest.VersionName}-{matched.Key}.apk"
                    : matched.Value.ApkFileName.Trim();
                sizeBytes = matched.Value.ApkSizeBytes;
                sha256 = matched.Value.Sha256;
            }
        }

        var presigned = await storage.CreatePresignedDownloadAsync(
            new PresignedDownloadRequest(
                FileAssetId: "mobile-release-android",
                ObjectKey: objectKey,
                FileName: fileName,
                MimeType: "application/vnd.android.package-archive",
                Inline: false,
                Expiry: TimeSpan.FromMinutes(30)),
            ct);

        return Results.Ok(new
        {
            available = true,
            platform = "android",
            abi = selectedAbi,
            versionCode,
            versionName = manifest.VersionName,
            apkFileName = fileName,
            apkSizeBytes = sizeBytes,
            sha256,
            releaseNotes = manifest.ReleaseNotes,
            mandatory = manifest.Mandatory,
            publishedAtUtc = manifest.PublishedAtUtc,
            downloadUrl = presigned.DownloadUrl,
            downloadUrlExpiresAtUtc = presigned.ExpiresAtUtc
        });
    }

    private static async Task<IResult> HandleBrevoWebhook(
        HttpContext http,
        BuildZyncDbContext db,
        IConfiguration configuration,
        ILogger<Program> logger,
        CancellationToken ct)
    {
        var configuredToken = configuration["BuildZync:Email:BrevoWebhookToken"]?.Trim();
        if (!string.IsNullOrWhiteSpace(configuredToken))
        {
            var supplied = (http.Request.Headers["X-Brevo-Webhook-Token"].FirstOrDefault()
                ?? http.Request.Query["token"].FirstOrDefault())?.Trim() ?? string.Empty;
            var expectedBytes = Encoding.UTF8.GetBytes(configuredToken);
            var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
            if (!CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes))
            {
                return Results.Unauthorized();
            }
        }

        using var doc = await JsonDocument.ParseAsync(http.Request.Body, cancellationToken: ct);
        var events = doc.RootElement.ValueKind == JsonValueKind.Array
            ? doc.RootElement.EnumerateArray().ToArray()
            : [doc.RootElement];

        var processed = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var item in events)
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var eventName = item.TryGetProperty("event", out var evEl) ? evEl.GetString()?.Trim() : null;
            var rawEmail = item.TryGetProperty("email", out var emEl) ? emEl.GetString()?.Trim().ToLowerInvariant() : null;
            var reason = item.TryGetProperty("reason", out var rsEl) ? rsEl.GetString()?.Trim() : null;

            if (string.IsNullOrWhiteSpace(eventName)
                || string.IsNullOrWhiteSpace(rawEmail)
                || !BounceEvents.Contains(eventName))
            {
                continue;
            }

            var pendingUser = await db.Users.SingleOrDefaultAsync(
                u => u.Email.ToLower() == rawEmail
                    && u.AccountState == AccountStates.Pending
                    && (u.AccountCategory == AccountCategories.ProjectOwner || u.AccountCategory == AccountCategories.ContractorPm),
                ct);
            if (pendingUser is null)
            {
                continue;
            }

            var unconsumed = await db.Set<AuthChallenge>()
                .Where(c => c.UserId == pendingUser.Id
                    && c.Purpose == ContractorRegistrationService.RegistrationOtpPurpose
                    && c.ConsumedAt == null)
                .ToListAsync(ct);

            foreach (var challenge in unconsumed)
            {
                challenge.ConsumedAt = now;
            }

            pendingUser.AccountState = AccountStates.Deactivated;
            processed++;

            logger.LogWarning(
                "Brevo {Event} received for pending registration {Email}: {Reason}",
                eventName,
                rawEmail,
                reason ?? "Undeliverable mailbox");
        }

        if (processed > 0)
        {
            await db.SaveChangesAsync(ct);
        }

        return Results.Ok(new { processed });
    }
}
