using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

public sealed class EfGoogleIdentityDirectory : IGoogleIdentityDirectory
{
    private readonly BuildZyncDbContext _dbContext;

    public EfGoogleIdentityDirectory(BuildZyncDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public LinkedGoogleAccount? FindByIssuerAndSubject(string issuer, string subject)
    {
        var link = _dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .FirstOrDefault(x => x.Issuer == issuer && x.Subject == subject && x.LinkStatus == "Active");

        if (link is null)
        {
            return null;
        }

        var user = _dbContext.Users
            .AsNoTracking()
            .FirstOrDefault(u => u.Id == link.UserId);

        if (user is null)
        {
            return null;
        }

        string? orgVerification = null;
        if (!string.IsNullOrWhiteSpace(user.OrganisationId))
        {
            orgVerification = _dbContext.Organisations
                .AsNoTracking()
                .Where(o => o.Id == user.OrganisationId)
                .Select(o => o.VerificationState)
                .FirstOrDefault();
        }

        return new LinkedGoogleAccount(
            user.Id,
            user.Email,
            user.AccountCategory,
            user.AccountState,
            orgVerification,
            user.FullName,
            user.OrganisationId);
    }

    public bool EmailIsUsedByUnlinkedAccount(string email, string issuer, string subject)
    {
        var normalized = (email ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return false;
        }

        var existingUser = _dbContext.Users
            .AsNoTracking()
            .FirstOrDefault(u => u.Email.ToLower() == normalized);

        if (existingUser is null)
        {
            return false;
        }

        var hasCurrentLink = _dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .Any(x => x.UserId == existingUser.Id && x.Issuer == issuer && x.Subject == subject && x.LinkStatus == "Active");

        return !hasCurrentLink;
    }

    public string? FindAccountStateByEmail(string email)
    {
        var normalized = email.Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        return _dbContext.Users
            .AsNoTracking()
            .Where(u => u.Email.ToLower() == normalized)
            .Select(u => u.AccountState)
            .FirstOrDefault();
    }

    public LinkedGoogleAccount? TryLinkVerifiedEmailAccount(
        string email,
        string issuer,
        string subject,
        string clientPlatform,
        DateTimeOffset now)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var existingUser = _dbContext.Users
            .FirstOrDefault(u => u.Email.ToLower() == normalized);

        if (existingUser is null
            || (existingUser.AccountState != AccountStates.Active
                && existingUser.AccountState != AccountStates.Pending))
        {
            return null;
        }

        // Never auto-link privileged Admin or invited-only SiteSupervisor accounts,
        // and require the existing account category to match the requested client platform.
        var isEligibleForPlatform =
            (string.Equals(clientPlatform, GoogleClientPlatforms.AngularContractor, StringComparison.Ordinal)
                && string.Equals(existingUser.AccountCategory, AccountCategories.ContractorPm, StringComparison.OrdinalIgnoreCase))
            || (string.Equals(clientPlatform, GoogleClientPlatforms.FlutterOwner, StringComparison.Ordinal)
                && string.Equals(existingUser.AccountCategory, AccountCategories.ProjectOwner, StringComparison.OrdinalIgnoreCase));

        if (!isEligibleForPlatform)
        {
            return null;
        }

        var alreadyHasActiveGoogleLink = _dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .Any(x => x.UserId == existingUser.Id && x.ProviderCode == "google" && x.LinkStatus == "Active");

        if (alreadyHasActiveGoogleLink)
        {
            return null;
        }

        if (existingUser.AccountState == AccountStates.Pending)
        {
            // Google cryptographically verified email ownership (email_verified=true),
            // which satisfies email verification for self-registered Owner/Contractor accounts.
            existingUser.AccountState = AccountStates.Active;
            existingUser.LastLoginAt = now;
        }

        var link = new UserExternalIdentity
        {
            Id = "uei_" + Guid.NewGuid().ToString("N")[..24],
            UserId = existingUser.Id,
            ProviderCode = "google",
            Issuer = issuer,
            Subject = subject,
            EmailAtLink = normalized,
            EmailVerifiedAtLink = true,
            LinkMethod = "VerifiedEmailAutoLink",
            LinkedByUserId = existingUser.Id,
            LinkedAt = now,
            LastAuthenticatedAt = now,
            LinkStatus = "Active"
        };

        _dbContext.Set<UserExternalIdentity>().Add(link);
        _dbContext.SaveChanges();

        string? orgVerification = null;
        if (!string.IsNullOrWhiteSpace(existingUser.OrganisationId))
        {
            orgVerification = _dbContext.Organisations
                .AsNoTracking()
                .Where(o => o.Id == existingUser.OrganisationId)
                .Select(o => o.VerificationState)
                .FirstOrDefault();
        }

        return new LinkedGoogleAccount(
            existingUser.Id,
            existingUser.Email,
            existingUser.AccountCategory,
            existingUser.AccountState,
            orgVerification,
            existingUser.FullName,
            existingUser.OrganisationId);
    }
}
