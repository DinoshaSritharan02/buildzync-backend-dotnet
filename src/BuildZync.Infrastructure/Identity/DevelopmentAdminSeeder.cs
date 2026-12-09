using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BuildZync.Infrastructure.Identity;

/// <summary>
/// Seeds a local Development PlatformAdmin user strictly when running the direct API host
/// in Development with explicit user-secrets credentials configured.
/// </summary>
public static class DevelopmentAdminSeeder
{
    public static async Task SeedIfConfiguredAsync(
        IServiceProvider services,
        IHostEnvironment environment,
        IConfiguration configuration,
        bool isDirectApiHost,
        CancellationToken cancellationToken = default)
    {
        if (!environment.IsDevelopment() || !isDirectApiHost)
        {
            return;
        }

        var email = configuration["BuildZync:LocalDev:AdminSeed:Email"]?.Trim().ToLowerInvariant();
        var password = configuration["BuildZync:LocalDev:AdminSeed:Password"]?.Trim();
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            return;
        }

        var fullName = configuration["BuildZync:LocalDev:AdminSeed:FullName"]?.Trim();
        if (string.IsNullOrWhiteSpace(fullName))
        {
            fullName = "BuildZync Platform Admin";
        }

        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<BuildZyncDbContext>();
        var passwordHasher = scope.ServiceProvider.GetRequiredService<IContractorPasswordHasher>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>()
            .CreateLogger(nameof(DevelopmentAdminSeeder));

        var existing = await dbContext.Users
            .SingleOrDefaultAsync(u => u.Email.ToLower() == email, cancellationToken);

        if (existing is not null)
        {
            var forcePromote = string.Equals(
                configuration["BuildZync:LocalDev:AdminSeed:ForcePromote"],
                "true",
                StringComparison.OrdinalIgnoreCase);
            var changed = false;
            if (!string.Equals(existing.AccountCategory, AccountCategories.PlatformAdmin, StringComparison.Ordinal))
            {
                if (!forcePromote)
                {
                    logger.LogWarning(
                        "Skipping local dev PlatformAdmin seed because {Email} already exists as {Category}.",
                        email,
                        existing.AccountCategory);
                    return;
                }

                logger.LogWarning(
                    "Force-promoting local user {Email} from {Category} to PlatformAdmin (AdminSeed:ForcePromote=true).",
                    email,
                    existing.AccountCategory);
                existing.AccountCategory = AccountCategories.PlatformAdmin;
                changed = true;
            }

            if (!string.Equals(existing.FullName, fullName, StringComparison.Ordinal))
            {
                existing.FullName = fullName;
                changed = true;
            }

            if (string.IsNullOrWhiteSpace(existing.PasswordHash)
                || !passwordHasher.VerifyPassword(password, existing.PasswordHash))
            {
                existing.PasswordHash = passwordHasher.HashPassword(password);
                existing.TokenVersion += 1;
                changed = true;
            }

            if (existing.AccountState != AccountStates.Active
                || !existing.MfaEnabled
                || existing.MustChangePassword
                || existing.FailedLoginAttempts != 0)
            {
                existing.AccountState = AccountStates.Active;
                existing.MfaEnabled = true;
                existing.MustChangePassword = false;
                existing.FailedLoginAttempts = 0;
                changed = true;
            }

            if (changed)
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                logger.LogInformation("Updated local Development PlatformAdmin user {Email} from configuration.", email);
            }

            return;
        }

        var admin = new User
        {
            Id = "usr_adm_dev_" + Guid.NewGuid().ToString("N")[..12],
            FullName = fullName,
            Email = email,
            Phone = "+94 773920035",
            PasswordHash = passwordHasher.HashPassword(password),
            MustChangePassword = false,
            AccountCategory = AccountCategories.PlatformAdmin,
            AccountState = AccountStates.Active,
            MfaEnabled = true,
            PreferredLocale = "en",
            RegisteredAt = DateTimeOffset.UtcNow,
            TokenVersion = 1,
            FailedLoginAttempts = 0
        };

        dbContext.Users.Add(admin);
        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Seeded local Development PlatformAdmin user {Email} (MFA enabled).", email);
    }
}
