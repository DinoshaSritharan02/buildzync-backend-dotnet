using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.Onboarding;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

public sealed class Pbkdf2ContractorPasswordHasher : IContractorPasswordHasher
{
    private const int SaltBytes = 16;
    private const int KeyBytes = 32;
    private const int Iterations = 100_000;
    private const string Prefix = "v1";

    public string HashPassword(string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(password);
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var derived = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, KeyBytes);
        return $"{Prefix}${Convert.ToBase64String(salt)}${Convert.ToBase64String(derived)}";
    }

    public bool VerifyPassword(string password, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(storedHash))
        {
            return false;
        }

        var parts = storedHash.Split('$', StringSplitOptions.None);
        if (parts.Length != 3 || !string.Equals(parts[0], Prefix, StringComparison.Ordinal))
        {
            return false;
        }

        try
        {
            var salt = Convert.FromBase64String(parts[1]);
            var expected = Convert.FromBase64String(parts[2]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA512, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }
}

public sealed class DevLoggingOtpNotificationSink(
    ILogger<DevLoggingOtpNotificationSink> logger,
    IHostEnvironment environment,
    IConfiguration? configuration = null,
    IOtpEmailBackgroundQueue? emailBackgroundQueue = null) : IOtpNotificationSink
{
    private static readonly HttpClient BrevoHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(10)
    };

    private sealed record EmailTransportConfig(
        string? BrevoApiKey,
        string? SmtpHost,
        string? FromAddress,
        string FromName)
    {
        public bool HasBrevo => !string.IsNullOrWhiteSpace(BrevoApiKey) && !string.IsNullOrWhiteSpace(FromAddress);
        public bool HasSmtp => !string.IsNullOrWhiteSpace(SmtpHost) && !string.IsNullOrWhiteSpace(FromAddress);
        public bool HasAny => HasBrevo || HasSmtp;
    }

    public Task DeliverRegistrationOtpAsync(
        string email,
        string fullName,
        string code,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default) =>
        DeliverChallengeAsync(email, fullName, code, OtpNotificationKind.ContractorRegistration, expiresAt, cancellationToken);

    public async Task DeliverChallengeAsync(
        string email,
        string fullName,
        string code,
        OtpNotificationKind kind,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        if (environment.IsDevelopment())
        {
            var label = kind switch
            {
                OtpNotificationKind.OwnerRegistration => "Project Owner verification code",
                OtpNotificationKind.PasswordRecovery => "Password recovery code",
                OtpNotificationKind.AdminLoginMfa => "Admin MFA verification code",
                _ => "Contractor verification code"
            };
            logger.LogInformation(
                "[DEV OTP] {Label} for {Email}: {OtpCode} (expires {ExpiresAt})",
                label,
                email,
                code,
                expiresAt);
        }

        var transport = ResolveEmailTransport("BuildZync Security");
        if (!transport.HasAny)
        {
            if (!string.IsNullOrWhiteSpace(transport.BrevoApiKey) || !string.IsNullOrWhiteSpace(transport.SmtpHost))
            {
                logger.LogWarning(
                    "Email provider is configured, but BuildZync:Email:FromAddress / BuildZync:Smtp:FromAddress is missing. Skipping email send for {Email}.",
                    email);
            }
            else
            {
                logger.LogInformation(
                    "Transactional {Kind} notification queued cleanly for {Email} (email transport not configured on host; expires {ExpiresAt}).",
                    kind,
                    email,
                    expiresAt);
            }

            return;
        }

        var (subject, heading, intro) = kind switch
        {
            OtpNotificationKind.OwnerRegistration => (
                "BuildZync Account Verification Code",
                "Verify Your BuildZync Owner Account",
                "Use the 6-digit verification code below to activate your BuildZync Project Owner account:"),
            OtpNotificationKind.PasswordRecovery => (
                "BuildZync Password Recovery Code",
                "Reset Your BuildZync Password",
                "Use the 6-digit recovery code below to reset your password:"),
            OtpNotificationKind.AdminLoginMfa => (
                $"BuildZync Platform Admin MFA Code ({DateTimeOffset.UtcNow:HH:mm:ss} UTC)",
                "Platform Admin Multi-Factor Verification",
                "Enter the 6-digit security code below to complete your Admin Console sign-in:"),
            _ => (
                "BuildZync Account Verification Code",
                "Verify Your BuildZync Account",
                "Use the 6-digit verification code below to activate your BuildZync contractor workspace:")
        };

        var plainText =
            $"Hello {fullName},\n\n" +
            $"{intro}\n\n" +
            $"    {code}\n\n" +
            $"This code expires at {expiresAt:yyyy-MM-dd HH:mm:ss} UTC and allows up to 5 verification attempts.\n" +
            $"If you did not initiate this request, you can safely ignore this message.\n\n" +
            $"— {transport.FromName}";

        var htmlBody = BuildHtmlBody(heading, fullName, intro, code, expiresAt, transport.FromName);

        await DispatchEmailAsync(
            transport,
            email,
            fullName,
            subject,
            plainText,
            htmlBody,
            kind.ToString(),
            cancellationToken);
    }

    public async Task DeliverStaffInvitationAsync(
        string email,
        string fullName,
        string organisationName,
        string role,
        string activationUrl,
        DateTimeOffset expiresAt,
        CancellationToken cancellationToken = default)
    {
        if (environment.IsDevelopment())
        {
            logger.LogInformation(
                "[DEV INVITE] {Role} invitation for {FullName} <{Email}> ({Organisation}): {ActivationUrl} (expires {ExpiresAt})",
                role,
                fullName,
                email,
                organisationName,
                activationUrl,
                expiresAt);
        }

        var transport = ResolveEmailTransport("BuildZync Team");
        if (!transport.HasAny)
        {
            logger.LogInformation(
                "Staff invitation queued for {Email} (email transport not configured on host; link: {ActivationUrl}).",
                email,
                activationUrl);
            return;
        }

        var roleLabel = string.Equals(role, "SiteEngineer", StringComparison.OrdinalIgnoreCase)
            ? "Site Engineer"
            : "Site Supervisor";
        var subject = $"You're invited to join {organisationName} on BuildZync ({roleLabel})";
        var plainText =
            $"Hello {fullName},\n\n" +
            $"{organisationName} has registered you as a {roleLabel} on BuildZync.\n\n" +
            $"Open your single-use activation link below to set your personal password and activate your account:\n\n" +
            $"    {activationUrl}\n\n" +
            $"This invitation link expires on {expiresAt:yyyy-MM-dd HH:mm:ss} UTC.\n" +
            $"If you were not expecting this invitation, you can safely ignore this email.\n\n" +
            $"— {transport.FromName}";

        var htmlBody = BuildStaffInvitationHtmlBody(fullName, organisationName, roleLabel, activationUrl, expiresAt, transport.FromName);

        await DispatchEmailAsync(
            transport,
            email,
            fullName,
            subject,
            plainText,
            htmlBody,
            "StaffInvitation",
            cancellationToken);
    }

    /// <summary>
    /// Synchronously attempts durable notification email dispatch (no fire-and-forget channel)
    /// so <c>NotificationOutboxDispatcher</c> can commit exact delivery/retry state in PostgreSQL.
    /// </summary>
    internal async Task<(bool Dispatched, string? ProviderMessageId, string? ErrorCode)> TryDeliverNotificationEmailAsync(
        string email,
        string fullName,
        string subject,
        string plainText,
        CancellationToken cancellationToken = default)
    {
        var transport = ResolveEmailTransport("BuildZync Notifications");
        if (!transport.HasAny)
        {
            logger.LogInformation("Notification email recorded for {Email} (email transport unconfigured on host): {Subject}", email, subject);
            return (true, "local-dev-log", null);
        }

        var safeBody = System.Net.WebUtility.HtmlEncode(plainText).Replace("\n", "<br/>");
        var html = $"<html><body style=\"font-family:Inter,Arial,sans-serif;color:#111827;\"><h3>{System.Net.WebUtility.HtmlEncode(subject)}</h3><p>{safeBody}</p></body></html>";

        try
        {
            if (transport.HasBrevo)
            {
                await SendBrevoMessageAsync(
                    email, fullName, subject, plainText, html,
                    transport.BrevoApiKey!, transport.FromAddress!, transport.FromName,
                    "OutboxNotification", rethrowOnFailure: true, cancellationToken);
            }
            else
            {
                await SendSmtpMessageAsync(
                    email, fullName, subject, plainText, html,
                    transport.SmtpHost!, transport.FromAddress!, transport.FromName,
                    "OutboxNotification", rethrowOnFailure: true, cancellationToken);
            }

            return (true, transport.HasBrevo ? "brevo-sent" : "smtp-sent", null);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Durable email delivery failed for {Email}.", email);
            return (false, null, ex.GetType().Name);
        }
    }

    private EmailTransportConfig ResolveEmailTransport(string defaultFromName)
    {
        var brevoApiKey = configuration?["BuildZync:Email:BrevoApiKey"]?.Trim();
        var smtpHost = configuration?["BuildZync:Smtp:Host"]?.Trim();
        var fromAddress = (configuration?["BuildZync:Email:FromAddress"]
            ?? configuration?["BuildZync:Smtp:FromAddress"]
            ?? configuration?["BuildZync:Smtp:Username"])?.Trim();
        var fromName = (configuration?["BuildZync:Email:FromName"] ?? configuration?["BuildZync:Smtp:FromName"])?.Trim();
        if (string.IsNullOrWhiteSpace(fromName))
        {
            fromName = defaultFromName;
        }

        return new EmailTransportConfig(brevoApiKey, smtpHost, fromAddress, fromName);
    }

    private Task DispatchEmailAsync(
        EmailTransportConfig transport,
        string email,
        string fullName,
        string subject,
        string plainText,
        string htmlBody,
        string kindLabel,
        CancellationToken cancellationToken)
    {
        Task SendCoreAsync(CancellationToken ct, bool rethrowOnFailure) =>
            transport.HasBrevo
                ? SendBrevoMessageAsync(
                    email,
                    fullName,
                    subject,
                    plainText,
                    htmlBody,
                    transport.BrevoApiKey!,
                    transport.FromAddress!,
                    transport.FromName,
                    kindLabel,
                    rethrowOnFailure,
                    ct)
                : SendSmtpMessageAsync(
                    email,
                    fullName,
                    subject,
                    plainText,
                    htmlBody,
                    transport.SmtpHost!,
                    transport.FromAddress!,
                    transport.FromName,
                    kindLabel,
                    rethrowOnFailure,
                    ct);

        if (emailBackgroundQueue is not null &&
            emailBackgroundQueue.TryEnqueue(ct => SendCoreAsync(ct, rethrowOnFailure: false)))
        {
            return Task.CompletedTask;
        }

        return SendCoreAsync(cancellationToken, rethrowOnFailure: !environment.IsDevelopment());
    }

    private async Task SendBrevoMessageAsync(
        string email,
        string fullName,
        string subject,
        string plainText,
        string htmlBody,
        string apiKey,
        string fromAddress,
        string fromName,
        string kindLabel,
        bool rethrowOnFailure,
        CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email");
            request.Headers.Add("api-key", apiKey);
            request.Headers.Add("accept", "application/json");
            request.Content = JsonContent.Create(new
            {
                sender = new { name = fromName, email = fromAddress },
                to = new[] { new { email, name = string.IsNullOrWhiteSpace(fullName) ? email : fullName } },
                subject,
                textContent = plainText,
                htmlContent = htmlBody
            });

            using var response = await BrevoHttpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                throw new InvalidOperationException(
                    $"Brevo API returned {(int)response.StatusCode} ({response.ReasonPhrase}): {body}");
            }

            logger.LogInformation("Brevo HTTPS {Kind} message delivered for {Email}.", kindLabel, email);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            logger.LogError(ex, "Brevo HTTPS delivery failed for {Kind} to {Email}.", kindLabel, email);
            if (rethrowOnFailure)
            {
                throw;
            }
        }
    }

    private async Task SendSmtpMessageAsync(
        string email,
        string fullName,
        string subject,
        string plainText,
        string htmlBody,
        string host,
        string fromAddress,
        string fromName,
        string kindLabel,
        bool rethrowOnFailure,
        CancellationToken cancellationToken)
    {
        var port = int.TryParse(configuration?["BuildZync:Smtp:Port"], out var parsedPort) ? parsedPort : 587;
        var enableSsl = !bool.TryParse(configuration?["BuildZync:Smtp:EnableSsl"], out var parsedSsl) || parsedSsl;
        var username = configuration?["BuildZync:Smtp:Username"]?.Trim();
        var password = NormalizeSmtpPassword(host, configuration?["BuildZync:Smtp:Password"]);

        if (!string.IsNullOrWhiteSpace(username) && string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning(
                "BuildZync:Smtp:Username is configured for {Host}, but BuildZync:Smtp:Password is empty.",
                host);
        }

        try
        {
            await Ipv4SmtpMailSender.SendAsync(
                host,
                port,
                enableSsl,
                username,
                password,
                fromAddress,
                fromName,
                email,
                fullName,
                subject,
                plainText,
                htmlBody,
                connectTimeoutPerAddress: TimeSpan.FromSeconds(5),
                cancellationToken);

            logger.LogInformation("SMTP {Kind} message delivered for {Email} via {Host}:{Port}.", kindLabel, email, host, port);
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException or InvalidOperationException or TimeoutException)
        {
            logger.LogError(ex, "SMTP delivery failed for {Kind} to {Email} via {Host}:{Port}.", kindLabel, email, host, port);
            if (rethrowOnFailure)
            {
                throw;
            }
        }
    }

    private static string? NormalizeSmtpPassword(string host, string? rawPassword)
    {
        if (string.IsNullOrWhiteSpace(rawPassword))
        {
            return null;
        }

        var trimmed = rawPassword.Trim();
        // Google displays 16-character App Passwords in four space-separated groups; strip spaces for smtp.gmail.com.
        if (host.Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase))
        {
            var compact = string.Concat(trimmed.Where(c => !char.IsWhiteSpace(c)));
            if (compact.Length == 16 && trimmed.Length == 19)
            {
                return compact;
            }
        }

        return trimmed;
    }

    private static string BuildHtmlBody(
        string heading,
        string fullName,
        string intro,
        string code,
        DateTimeOffset expiresAt,
        string fromName)
    {
        var safeHeading = WebUtility.HtmlEncode(heading);
        var safeName = WebUtility.HtmlEncode(fullName);
        var safeIntro = WebUtility.HtmlEncode(intro);
        var safeCode = WebUtility.HtmlEncode(code);
        var safeFrom = WebUtility.HtmlEncode(fromName);
        var safeExpiry = WebUtility.HtmlEncode($"{expiresAt:yyyy-MM-dd HH:mm:ss} UTC");

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <body style="margin:0;padding:24px;background:#f4f6f9;font-family:Segoe UI,Arial,sans-serif;color:#111827;">
              <div style="max-width:520px;margin:0 auto;background:#ffffff;border:1px solid #e5e7eb;border-radius:12px;padding:28px;">
                <h2 style="margin:0 0 12px;font-size:20px;color:#0f172a;">{safeHeading}</h2>
                <p style="margin:0 0 12px;font-size:14px;line-height:1.6;">Hello {safeName},</p>
                <p style="margin:0 0 18px;font-size:14px;line-height:1.6;">{safeIntro}</p>
                <div style="margin:0 0 18px;padding:16px;background:#f8fafc;border:1px solid #cbd5e1;border-radius:10px;text-align:center;">
                  <span style="font-family:Consolas,monospace;font-size:32px;font-weight:700;letter-spacing:8px;color:#0f172a;">{safeCode}</span>
                </div>
                <p style="margin:0 0 10px;font-size:13px;color:#475569;">This code expires at <strong>{safeExpiry}</strong> and allows up to 5 verification attempts.</p>
                <p style="margin:0 0 18px;font-size:13px;color:#64748b;">If you did not initiate this request, you can safely ignore this message.</p>
                <p style="margin:0;font-size:13px;color:#334155;">— {safeFrom}</p>
              </div>
            </body>
            </html>
            """;
    }

    private static string BuildStaffInvitationHtmlBody(
        string fullName,
        string organisationName,
        string roleLabel,
        string activationUrl,
        DateTimeOffset expiresAt,
        string fromName)
    {
        var safeName = WebUtility.HtmlEncode(fullName);
        var safeOrg = WebUtility.HtmlEncode(organisationName);
        var safeRole = WebUtility.HtmlEncode(roleLabel);
        var safeUrl = WebUtility.HtmlEncode(activationUrl);
        var safeFrom = WebUtility.HtmlEncode(fromName);
        var safeExpiry = WebUtility.HtmlEncode($"{expiresAt:yyyy-MM-dd HH:mm:ss} UTC");

        return $"""
            <!DOCTYPE html>
            <html lang="en">
            <body style="margin:0;padding:24px;background:#f4f6f9;font-family:Segoe UI,Arial,sans-serif;color:#111827;">
              <div style="max-width:560px;margin:0 auto;background:#ffffff;border:1px solid #e5e7eb;border-radius:12px;padding:28px;">
                <h2 style="margin:0 0 12px;font-size:20px;color:#0f172a;">Activate Your BuildZync {safeRole} Account</h2>
                <p style="margin:0 0 12px;font-size:14px;line-height:1.6;">Hello {safeName},</p>
                <p style="margin:0 0 18px;font-size:14px;line-height:1.6;">
                  <strong>{safeOrg}</strong> has invited you to join BuildZync as a <strong>{safeRole}</strong>.
                  Click below to verify your details and create your personal password:
                </p>
                <div style="margin:0 0 20px;text-align:center;">
                  <a href="{safeUrl}" style="display:inline-block;padding:12px 24px;background:#ea580c;color:#ffffff;text-decoration:none;font-weight:600;border-radius:8px;font-size:14px;">
                    Activate Staff Account
                  </a>
                </div>
                <p style="margin:0 0 10px;font-size:12px;color:#475569;word-break:break-all;">
                  Or copy and open this single-use link: <a href="{safeUrl}" style="color:#0284c7;">{safeUrl}</a>
                </p>
                <p style="margin:0 0 10px;font-size:13px;color:#475569;">This invitation expires at <strong>{safeExpiry}</strong>.</p>
                <p style="margin:0 0 18px;font-size:13px;color:#64748b;">If you were not expecting this invitation, you can safely ignore this message.</p>
                <p style="margin:0;font-size:13px;color:#334155;">— {safeFrom}</p>
              </div>
            </body>
            </html>
            """;
    }
}
