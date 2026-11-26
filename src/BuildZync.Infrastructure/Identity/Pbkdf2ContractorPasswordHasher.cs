using System.Net;
using System.Net.Mail;
using System.Net.Mime;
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
    IConfiguration? configuration = null) : IOtpNotificationSink
{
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

        var host = configuration?["BuildZync:Smtp:Host"]?.Trim();
        var fromAddress = (configuration?["BuildZync:Smtp:FromAddress"] ?? configuration?["BuildZync:Smtp:Username"])?.Trim();
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromAddress))
        {
            if (!string.IsNullOrWhiteSpace(host))
            {
                logger.LogWarning(
                    "BuildZync:Smtp:Host is set ({Host}), but BuildZync:Smtp:FromAddress / Username is missing. Skipping SMTP send for {Email}.",
                    host,
                    email);
            }
            else
            {
                logger.LogInformation(
                    "Transactional {Kind} notification queued cleanly for {Email} (SMTP not configured on host; expires {ExpiresAt}).",
                    kind,
                    email,
                    expiresAt);
            }

            return;
        }

        var port = int.TryParse(configuration?["BuildZync:Smtp:Port"], out var parsedPort) ? parsedPort : 587;
        var enableSsl = !bool.TryParse(configuration?["BuildZync:Smtp:EnableSsl"], out var parsedSsl) || parsedSsl;
        var username = configuration?["BuildZync:Smtp:Username"]?.Trim();
        var password = NormalizeSmtpPassword(host, configuration?["BuildZync:Smtp:Password"]);
        var fromName = configuration?["BuildZync:Smtp:FromName"]?.Trim();
        if (string.IsNullOrWhiteSpace(fromName))
        {
            fromName = "BuildZync Security";
        }

        if (port == 465 && enableSsl)
        {
            logger.LogWarning(
                "BuildZync:Smtp:Port is 465; System.Net.Mail.SmtpClient uses explicit STARTTLS and usually requires port 587 for {Host}.",
                host);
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
                "BuildZync Platform Admin MFA Code",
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
            $"— {fromName}";

        var htmlBody = BuildHtmlBody(heading, fullName, intro, code, expiresAt, fromName);

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(fromAddress, fromName),
                Subject = subject,
                Body = plainText,
                IsBodyHtml = false,
                BodyEncoding = Encoding.UTF8,
                SubjectEncoding = Encoding.UTF8
            };
            message.To.Add(new MailAddress(email, fullName));
            message.AlternateViews.Add(
                AlternateView.CreateAlternateViewFromString(plainText, Encoding.UTF8, MediaTypeNames.Text.Plain));
            message.AlternateViews.Add(
                AlternateView.CreateAlternateViewFromString(htmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));

            using var smtp = new SmtpClient(host, port)
            {
                EnableSsl = enableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Timeout = 15_000
            };

            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password))
            {
                smtp.Credentials = new NetworkCredential(username, password);
            }
            else if (!string.IsNullOrWhiteSpace(username) && string.IsNullOrWhiteSpace(password))
            {
                logger.LogWarning(
                    "BuildZync:Smtp:Username is configured for {Host}, but BuildZync:Smtp:Password is empty.",
                    host);
            }

            await smtp.SendMailAsync(message, cancellationToken);
            logger.LogInformation("SMTP {Kind} message delivered for {Email} via {Host}:{Port}.", kind, email, host, port);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException or TimeoutException)
        {
            logger.LogError(ex, "SMTP delivery failed for {Kind} to {Email} via {Host}:{Port}.", kind, email, host, port);
            if (!environment.IsDevelopment())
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
}
