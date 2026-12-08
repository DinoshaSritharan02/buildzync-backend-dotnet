using System.Text.Json;
using System.Text.RegularExpressions;
using BuildZync.Application.Identity.Onboarding;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Shared email deliverability validator for Project Owner and Contractor PM registrations:
/// - Layer 1: Typo suggestions, disposable/placeholder blocklist, Gmail username rules, and live Cloudflare DNS-over-HTTPS MX lookup.
/// - Layer 2: Pluggable mailbox existence API (AbstractAPI / ZeroBounce / Kickbox) when configured via BuildZync:Email:VerificationApiKey.
/// Enforced when BuildZync:Email:StrictDeliverabilityCheck is true or host environment is Production.
/// </summary>
public sealed partial class DnsAndApiEmailDeliverabilityValidator(
    IConfiguration configuration,
    IHostEnvironment environment,
    ILogger<DnsAndApiEmailDeliverabilityValidator> logger,
    HttpClient? httpClient = null) : IEmailDeliverabilityValidator
{
    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(4)
    };

    private static readonly Dictionary<string, string> DomainTypoSuggestions = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gamil.com"] = "gmail.com",
        ["gmial.com"] = "gmail.com",
        ["gmal.com"] = "gmail.com",
        ["gmai.com"] = "gmail.com",
        ["gmali.com"] = "gmail.com",
        ["gmaul.com"] = "gmail.com",
        ["gmaill.com"] = "gmail.com",
        ["gmil.com"] = "gmail.com",
        ["gimail.com"] = "gmail.com",
        ["gmeil.com"] = "gmail.com",
        ["gnail.com"] = "gmail.com",
        ["gmail.co"] = "gmail.com",
        ["gmail.cm"] = "gmail.com",
        ["gmail.con"] = "gmail.com",
        ["gmail.om"] = "gmail.com",
        ["gmail.co.uk"] = "gmail.com"
    };

    private static readonly HashSet<string> DisposableOrPlaceholderDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "mailinator.com",
        "tempmail.com",
        "temp-mail.org",
        "guerrillamail.com",
        "10minutemail.com",
        "yopmail.com",
        "sharklasers.com",
        "trashmail.com",
        "throwawaymail.com",
        "dispostable.com",
        "fakeinbox.com",
        "getnada.com",
        "maildrop.cc",
        "example.com",
        "example.org",
        "example.net",
        "test.com",
        "invalid",
        "localhost"
    };

    private readonly HttpClient client = httpClient ?? SharedHttpClient;

    [GeneratedRegex("^[a-z0-9.]+$", RegexOptions.Compiled)]
    private static partial Regex GmailAllowedCharsRegex();

    internal static EmailDeliverabilityResult ValidateStrictGmailSyntax(string? rawEmail)
    {
        var email = (rawEmail ?? string.Empty).Trim().ToLowerInvariant();
        var atIndex = email.IndexOf('@');
        if (atIndex <= 0 || atIndex >= email.Length - 1 || email.IndexOf('@', atIndex + 1) >= 0)
        {
            return EmailDeliverabilityResult.Invalid("Please enter a valid email address.");
        }

        var localPart = email[..atIndex];
        var domain = email[(atIndex + 1)..];
        var lastDot = domain.LastIndexOf('.');
        if (lastDot <= 0 || lastDot >= domain.Length - 2)
        {
            if (DisposableOrPlaceholderDomains.Contains(domain))
            {
                return EmailDeliverabilityResult.Invalid(
                    "Disposable or test email addresses are not allowed. Please use a real email address.");
            }
            return EmailDeliverabilityResult.Invalid($"The email domain '@{domain}' is not valid.");
        }

        if (DomainTypoSuggestions.TryGetValue(domain, out var suggested))
        {
            return EmailDeliverabilityResult.Invalid(
                $"Did you mean @{suggested}? Please enter a valid email address.");
        }

        if (DisposableOrPlaceholderDomains.Contains(domain))
        {
            return EmailDeliverabilityResult.Invalid(
                "Disposable or test email addresses are not allowed. Please use a real email address.");
        }

        if (!string.Equals(domain, "gmail.com", StringComparison.Ordinal))
        {
            return EmailDeliverabilityResult.Invalid(
                "Only @gmail.com email addresses are allowed for registration. Please enter a valid @gmail.com address.");
        }

        var plusIndex = localPart.IndexOf('+');
        var baseLocal = plusIndex >= 0 ? localPart[..plusIndex] : localPart;
        if (baseLocal.Length is < 6 or > 30
            || baseLocal.StartsWith('.')
            || baseLocal.EndsWith('.')
            || baseLocal.Contains("..", StringComparison.Ordinal)
            || !GmailAllowedCharsRegex().IsMatch(baseLocal))
        {
            return EmailDeliverabilityResult.Invalid(
                "This is not a valid Gmail address. Gmail usernames must be 6–30 characters using letters, numbers, or single periods.");
        }

        return EmailDeliverabilityResult.Valid();
    }

    public async Task<EmailDeliverabilityResult> ValidateAsync(
        string normalizedEmail,
        CancellationToken cancellationToken = default)
    {
        var rawStrict = configuration["BuildZync:Email:StrictDeliverabilityCheck"];
        var strictEnabled = bool.TryParse(rawStrict, out var parsedStrict)
            ? parsedStrict
            : environment.IsProduction();
        if (!strictEnabled)
        {
            return EmailDeliverabilityResult.Valid();
        }

        var syntaxResult = ValidateStrictGmailSyntax(normalizedEmail);
        if (!syntaxResult.IsDeliverable)
        {
            return syntaxResult;
        }

        var email = (normalizedEmail ?? string.Empty).Trim().ToLowerInvariant();
        var atIndex = email.IndexOf('@');
        var domain = email[(atIndex + 1)..];

        var mxResult = await CheckMxRecordAsync(domain, cancellationToken);
        if (!mxResult.IsDeliverable)
        {
            return mxResult;
        }

        var apiResult = await CheckMailboxExistenceApiAsync(email, cancellationToken);
        if (!apiResult.IsDeliverable)
        {
            return apiResult;
        }

        return EmailDeliverabilityResult.Valid();
    }

    private async Task<EmailDeliverabilityResult> CheckMxRecordAsync(
        string domain,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://cloudflare-dns.com/dns-query?name={Uri.EscapeDataString(domain)}&type=MX");
            request.Headers.Add("Accept", "application/dns-json");

            using var response = await client.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Cloudflare DoH MX check returned HTTP {StatusCode} for domain {Domain}; allowing registration to continue.",
                    (int)response.StatusCode,
                    domain);
                return EmailDeliverabilityResult.Valid();
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;

            var status = root.TryGetProperty("Status", out var statusEl) && statusEl.ValueKind == JsonValueKind.Number
                ? statusEl.GetInt32()
                : -1;
            if (status == 3)
            {
                return EmailDeliverabilityResult.Invalid(
                    $"The email domain '@{domain}' does not exist. Please enter a valid email address.");
            }

            var hasMx = false;
            if (root.TryGetProperty("Answer", out var answerEl) && answerEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in answerEl.EnumerateArray())
                {
                    if (entry.TryGetProperty("type", out var typeEl)
                        && typeEl.ValueKind == JsonValueKind.Number
                        && typeEl.GetInt32() == 15)
                    {
                        hasMx = true;
                        break;
                    }
                }
            }

            if (!hasMx)
            {
                return EmailDeliverabilityResult.Invalid(
                    $"The email domain '@{domain}' cannot receive emails. Please enter a valid email address.");
            }

            return EmailDeliverabilityResult.Valid();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "DNS MX lookup failed for domain {Domain}; failing open.", domain);
            return EmailDeliverabilityResult.Valid();
        }
    }

    private async Task<EmailDeliverabilityResult> CheckMailboxExistenceApiAsync(
        string email,
        CancellationToken cancellationToken)
    {
        var apiKey = configuration["BuildZync:Email:VerificationApiKey"]?.Trim();
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return EmailDeliverabilityResult.Valid();
        }

        var provider = (configuration["BuildZync:Email:VerificationProvider"] ?? "AbstractApi").Trim();
        var endpoint = provider.ToUpperInvariant() switch
        {
            "ZEROBOUNCE" => $"https://api.zerobounce.net/v2/validate?api_key={Uri.EscapeDataString(apiKey)}&email={Uri.EscapeDataString(email)}",
            "KICKBOX" => $"https://api.kickbox.com/v2/verify?email={Uri.EscapeDataString(email)}&apikey={Uri.EscapeDataString(apiKey)}",
            _ => $"https://emailvalidation.abstractapi.com/v1/?api_key={Uri.EscapeDataString(apiKey)}&email={Uri.EscapeDataString(email)}"
        };

        try
        {
            using var response = await client.GetAsync(endpoint, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning(
                    "Email verification API ({Provider}) returned HTTP {StatusCode}; failing open.",
                    provider,
                    (int)response.StatusCode);
                return EmailDeliverabilityResult.Valid();
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var root = doc.RootElement;

            var invalidMailbox = provider.ToUpperInvariant() switch
            {
                "ZEROBOUNCE" => IsZeroBounceUndeliverable(root),
                "KICKBOX" => IsKickboxUndeliverable(root),
                _ => IsAbstractApiUndeliverable(root)
            };

            return invalidMailbox
                ? EmailDeliverabilityResult.Invalid(
                    "This email address does not exist or cannot receive mail. Please enter a valid, active Gmail address.")
                : EmailDeliverabilityResult.Valid();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            logger.LogWarning(ex, "Email verification API ({Provider}) failed; failing open.", provider);
            return EmailDeliverabilityResult.Valid();
        }
    }

    private static bool IsAbstractApiUndeliverable(JsonElement root)
    {
        if (root.TryGetProperty("deliverability", out var delivEl)
            && string.Equals(delivEl.GetString(), "UNDELIVERABLE", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (ReadNestedBool(root, "is_disposable_email") == true)
        {
            return true;
        }

        if (ReadNestedBool(root, "is_smtp_valid") == false)
        {
            return true;
        }

        return false;
    }

    private static bool IsZeroBounceUndeliverable(JsonElement root)
    {
        if (!root.TryGetProperty("status", out var statusEl))
        {
            return false;
        }

        var status = statusEl.GetString()?.Trim().ToLowerInvariant();
        return status is "invalid" or "spamtrap" or "abuse" or "do_not_mail";
    }

    private static bool IsKickboxUndeliverable(JsonElement root)
    {
        if (root.TryGetProperty("result", out var resultEl)
            && string.Equals(resultEl.GetString(), "undeliverable", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return root.TryGetProperty("disposable", out var dispEl)
            && dispEl.ValueKind == JsonValueKind.True;
    }

    private static bool? ReadNestedBool(JsonElement root, string propertyName)
    {
        if (!root.TryGetProperty(propertyName, out var prop))
        {
            return null;
        }

        if (prop.ValueKind == JsonValueKind.True) return true;
        if (prop.ValueKind == JsonValueKind.False) return false;
        if (prop.ValueKind == JsonValueKind.Object && prop.TryGetProperty("value", out var valEl))
        {
            if (valEl.ValueKind == JsonValueKind.True) return true;
            if (valEl.ValueKind == JsonValueKind.False) return false;
        }

        return null;
    }
}
