using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

public sealed class EfGoogleOnboardingDirectory(
    BuildZyncDbContext dbContext,
    IOidcLoginAttemptStore? attemptStore = null) : IOnboardingDirectory
{
    public async Task<(GoogleOnboardingTicket Ticket, string ClientPlatform)?> FindTicketAsync(
        string rawTicketId,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawTicketId))
        {
            return null;
        }

        var trimmed = rawTicketId.Trim();
        var upperHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)));
        var lowerHash = upperHash.ToLowerInvariant();

        if (attemptStore is MemoryOidcLoginAttemptStore memoryStore)
        {
            var memFound = memoryStore.FindUnredeemedTicket(upperHash, DateTimeOffset.UtcNow)
                ?? memoryStore.FindUnredeemedTicket(lowerHash, DateTimeOffset.UtcNow)
                ?? memoryStore.FindUnredeemedTicket(trimmed, DateTimeOffset.UtcNow);
            if (memFound is not null)
            {
                var foundTicket = memFound.Value.Ticket with { TicketId = trimmed };
                return (foundTicket, memFound.Value.ClientPlatform);
            }
        }

        var attempt = await dbContext.OidcLoginAttempts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.OnboardingTicketHash == upperHash
                    || a.OnboardingTicketHash == lowerHash
                    || a.OnboardingTicketHash == trimmed,
                cancellationToken);

        if (attempt is null
            || attempt.TicketRedeemedAt is not null
            || attempt.VerifiedIssuer is null
            || attempt.VerifiedSubject is null
            || attempt.TicketExpiresAt is null)
        {
            return null;
        }

        var ticket = new GoogleOnboardingTicket(
            trimmed,
            attempt.RequestedCategory,
            attempt.VerifiedIssuer,
            attempt.VerifiedSubject,
            attempt.VerifiedEmail,
            attempt.TicketExpiresAt.Value);

        return (ticket, attempt.ClientPlatform);
    }

    public bool EmailBelongsToOtherSubject(string email, string issuer, string subject)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var user = dbContext.Users
            .AsNoTracking()
            .SingleOrDefault(u => u.Email.ToLower() == normalized);

        if (user is null)
        {
            return false;
        }

        var matchesSubject = dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .Any(x => x.UserId == user.Id && x.Issuer == issuer && x.Subject == subject && x.LinkStatus == "Active");

        return !matchesSubject;
    }

    public bool SubjectExists(string issuer, string subject) =>
        dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .Any(x => x.Issuer == issuer && x.Subject == subject && x.LinkStatus == "Active");

    public bool BusinessRegNoExists(string businessRegNo)
    {
        var normalized = businessRegNo.Trim().ToLowerInvariant();
        return dbContext.Organisations
            .AsNoTracking()
            .Any(o => o.BusinessRegNo.ToLower() == normalized);
    }

    public bool TryConsumeTicket(string ticketId)
    {
        if (string.IsNullOrWhiteSpace(ticketId))
        {
            return false;
        }

        var trimmed = ticketId.Trim();
        var upperHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(trimmed)));
        var lowerHash = upperHash.ToLowerInvariant();
        var now = DateTimeOffset.UtcNow;

        if (attemptStore is MemoryOidcLoginAttemptStore memoryStore)
        {
            if (memoryStore.TryRedeemMemoryTicket(upperHash, now)
                || memoryStore.TryRedeemMemoryTicket(lowerHash, now)
                || memoryStore.TryRedeemMemoryTicket(trimmed, now))
            {
                return true;
            }
        }

        if (dbContext.Database.IsRelational())
        {
            var updated = dbContext.OidcLoginAttempts
                .Where(a => (a.OnboardingTicketHash == upperHash || a.OnboardingTicketHash == lowerHash || a.OnboardingTicketHash == trimmed)
                    && a.TicketRedeemedAt == null
                    && a.TicketExpiresAt > now)
                .ExecuteUpdate(setters => setters.SetProperty(a => a.TicketRedeemedAt, now));
            return updated == 1;
        }

        var entity = dbContext.OidcLoginAttempts.SingleOrDefault(
            a => a.OnboardingTicketHash == upperHash
                || a.OnboardingTicketHash == lowerHash
                || a.OnboardingTicketHash == trimmed);
        if (entity is null || entity.TicketRedeemedAt is not null || entity.TicketExpiresAt <= now)
        {
            return false;
        }

        entity.TicketRedeemedAt = now;
        dbContext.SaveChanges();
        return true;
    }

    public void Save(User user, UserExternalIdentity link, Organisation? organisation, OrganisationMembership? membership)
    {
        using var tx = dbContext.Database.IsRelational()
            ? dbContext.Database.BeginTransaction()
            : null;

        var targetOrgId = user.OrganisationId;
        user.OrganisationId = null;

        dbContext.Users.Add(user);
        dbContext.SaveChanges();

        dbContext.Set<UserExternalIdentity>().Add(link);
        if (organisation is not null)
        {
            dbContext.Organisations.Add(organisation);
            dbContext.Set<BuildZync.Domain.Modules.Administration.VerificationRequest>().Add(
                new BuildZync.Domain.Modules.Administration.VerificationRequest
                {
                    Id = "ver_" + Guid.NewGuid().ToString("N")[..16],
                    OrgId = organisation.Id,
                    SubmittedByUserId = user.Id,
                    CidaCertificateFileUrl = "pending_upload",
                    BrnDocumentUrl = "pending_upload",
                    Status = "PendingReview",
                    ChecklistState = """{"rowVersion":1,"evidenceVersion":0,"files":[],"checklist":[{"code":"CHK-BRN","label":"Business Registration Valid","description":"Verify Registrar of Companies BR document.","checked":false,"notes":""},{"code":"CHK-CIDA","label":"CIDA Registration Grade Confirmed","description":"Verify CIDA grade and certificate expiry.","checked":false,"notes":""},{"code":"CHK-TAX","label":"Tax Compliance Verified","description":"Verify TIN / tax clearance status.","checked":false,"notes":""},{"code":"CHK-ID","label":"PM Identity & Authorisation","description":"Confirm signatory identity and company authority.","checked":false,"notes":""}]}""",
                    CreatedAt = organisation.CreatedAt
                });
        }

        if (membership is not null)
        {
            dbContext.Set<OrganisationMembership>().Add(membership);
        }

        dbContext.SaveChanges();

        if (!string.IsNullOrWhiteSpace(targetOrgId))
        {
            user.OrganisationId = targetOrgId;
            dbContext.SaveChanges();
        }

        tx?.Commit();
    }

    public async Task ActivateOnboardedUserAsync(
        string userId,
        string? district,
        string? preferredLanguage,
        DateTimeOffset now,
        CancellationToken cancellationToken = default,
        string? passwordHash = null)
    {
        var user = await dbContext.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return;
        }

        user.AccountState = AccountStates.Active;
        user.LastLoginAt = now;
        if (!string.IsNullOrWhiteSpace(passwordHash))
        {
            user.PasswordHash = passwordHash;
            user.MustChangePassword = false;
            user.FailedLoginAttempts = 0;
        }

        if (!string.IsNullOrWhiteSpace(district))
        {
            user.Address = district.Trim();
        }

        if (!string.IsNullOrWhiteSpace(preferredLanguage))
        {
            var locale = preferredLanguage.Trim().ToLowerInvariant();
            if (locale is "en" or "si" or "ta")
            {
                user.PreferredLocale = locale;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
