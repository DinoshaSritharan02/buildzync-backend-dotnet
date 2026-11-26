using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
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

        var host = configuration?["BuildZync:Smtp:Host"];
        var fromAddress = configuration?["BuildZync:Smtp:FromAddress"] ?? configuration?["BuildZync:Smtp:Username"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(fromAddress))
        {
            logger.LogInformation(
                "Transactional {Kind} notification queued cleanly for {Email} (SMTP not configured on host; expires {ExpiresAt}).",
                kind,
                email,
                expiresAt);
            return;
        }

        var port = int.TryParse(configuration?["BuildZync:Smtp:Port"], out var parsedPort) ? parsedPort : 587;
        var enableSsl = !bool.TryParse(configuration?["BuildZync:Smtp:EnableSsl"], out var parsedSsl) || parsedSsl;
        var username = configuration?["BuildZync:Smtp:Username"];
        var password = configuration?["BuildZync:Smtp:Password"];
        var fromName = configuration?["BuildZync:Smtp:FromName"] ?? "BuildZync Security";

        var (subject, heading, intro) = kind switch
        {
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

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(fromAddress, fromName),
                Subject = subject,
                Body = plainText,
                IsBodyHtml = false
            };
            message.To.Add(new MailAddress(email, fullName));

            using var smtp = new SmtpClient(host, port)
            {
                EnableSsl = enableSsl,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false
            };

            if (!string.IsNullOrWhiteSpace(username) && !string.IsNullOrWhiteSpace(password))
            {
                smtp.Credentials = new NetworkCredential(username, password);
            }

            await smtp.SendMailAsync(message, cancellationToken);
            logger.LogInformation("SMTP {Kind} message delivered for {Email}.", kind, email);
        }
        catch (Exception ex) when (ex is SmtpException or InvalidOperationException)
        {
            logger.LogError(ex, "SMTP delivery failed for {Kind} to {Email}.", kind, email);
            if (!environment.IsDevelopment())
            {
                throw;
            }
        }
    }
}
