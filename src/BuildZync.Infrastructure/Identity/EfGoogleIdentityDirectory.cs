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
}
