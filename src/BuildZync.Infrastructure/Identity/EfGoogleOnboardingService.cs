using System.Security.Cryptography;
using System.Text;
using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Application.Identity.Onboarding;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Identity;

public sealed record CompleteGoogleOnboardingCommand(
    string OnboardingTicket,
    string? RequestedCategory,
    string FullName,
    string Email,
    string Phone,
    string? LegalName,
    string? TradingName,
    string? BusinessRegNo,
    string? CidaGrade,
    string? LocationSummary,
    string? HeadOfficeAddress,
    string? ClientSuppliedRole,
    string? ConsentVersion,
    DateTimeOffset Now,
    string? Password = null);

public sealed record CompleteGoogleOnboardingOutcome(
    bool Succeeded,
    OnboardingRejection Rejection,
    User? User,
    Organisation? Organisation,
    TrustedSessionCreationResult? Session,
    string? ErrorDetail);

/// <summary>
/// Atomically redeems a verified Google onboarding ticket from PostgreSQL,
/// creates the canonical User (+ Organisation/Membership for Contractors),
/// binds UserExternalIdentity (issuer + subject), and issues a trusted session.
/// </summary>
public sealed class EfGoogleOnboardingService(
    BuildZyncDbContext dbContext,
    IOidcLoginAttemptStore attemptStore,
    ITrustedSessionCreationService sessionCreator,
    IContractorPasswordHasher? passwordHasher = null)
{
    public async Task<CompleteGoogleOnboardingOutcome> CompleteAsync(
        CompleteGoogleOnboardingCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(command.ClientSuppliedRole))
        {
            return Fail(OnboardingRejection.ClientRoleRejected, "Client-supplied role overrides are rejected.");
        }

        if (string.IsNullOrWhiteSpace(command.OnboardingTicket))
        {
            return Fail(OnboardingRejection.ExpiredTicket, "Onboarding ticket is required.");
        }

        if (string.IsNullOrWhiteSpace(command.FullName)
            || string.IsNullOrWhiteSpace(command.Email)
            || string.IsNullOrWhiteSpace(command.Phone))
        {
            return Fail(OnboardingRejection.MissingFields, "FullName, Email, and Phone are required.");
        }

        string? passwordHash = null;
        if (!string.IsNullOrWhiteSpace(command.Password))
        {
            if (command.Password.Trim().Length < 8)
            {
                return Fail(OnboardingRejection.MissingFields, "Password must be at least 8 characters long.");
            }

            if (passwordHasher is not null)
            {
                passwordHash = passwordHasher.HashPassword(command.Password);
            }
        }

        var normalizedEmail = command.Email.Trim();

        await using var transaction = dbContext.Database.IsRelational()
            ? await dbContext.Database.BeginTransactionAsync(cancellationToken)
            : null;

        OidcLoginAttemptEntity? redeemedAttempt = null;
        if (attemptStore is EfOidcLoginAttemptStore efStore)
        {
            var ticketHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command.OnboardingTicket)));
            if (!efStore.TryRedeemOnboardingTicket(ticketHash, command.Now, out redeemedAttempt) || redeemedAttempt is null)
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return Fail(OnboardingRejection.ReplayedTicket, "Onboarding ticket is invalid, expired, or already used.");
            }
        }
        else
        {
            return Fail(OnboardingRejection.ExpiredTicket, "Database-backed OIDC onboarding store is required.");
        }

        var expectedCategory = redeemedAttempt.RequestedCategory;
        if (GoogleAuthenticationRules.IsAdminCategory(expectedCategory)
            || GoogleAuthenticationRules.IsSupervisorSelfRegistration(expectedCategory)
            || !GoogleAuthenticationRules.IsApprovedSelfServiceCategory(expectedCategory))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Fail(OnboardingRejection.CategoryRejected, "Account category is not eligible for Google onboarding.");
        }

        if (!string.IsNullOrWhiteSpace(command.RequestedCategory))
        {
            var normalizedRequested = NormalizeWireCategory(command.RequestedCategory);
            if (!string.Equals(normalizedRequested, expectedCategory, StringComparison.Ordinal))
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return Fail(OnboardingRejection.CategoryRejected, "Requested category does not match the verified onboarding attempt.");
            }
        }

        if (string.IsNullOrWhiteSpace(redeemedAttempt.VerifiedIssuer)
            || string.IsNullOrWhiteSpace(redeemedAttempt.VerifiedSubject))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Fail(OnboardingRejection.ExpiredTicket, "Onboarding attempt lacks verified external identity claims.");
        }

        if (!string.IsNullOrWhiteSpace(redeemedAttempt.VerifiedEmail)
            && !string.Equals(redeemedAttempt.VerifiedEmail.Trim(), normalizedEmail, StringComparison.OrdinalIgnoreCase))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Fail(OnboardingRejection.EmailCollision, "Email must match the verified Google account.");
        }

        var isContractor = string.Equals(expectedCategory, GoogleWireCategories.ContractorPm, StringComparison.Ordinal);
        if (isContractor
            && (string.IsNullOrWhiteSpace(command.LegalName)
                || string.IsNullOrWhiteSpace(command.TradingName)
                || string.IsNullOrWhiteSpace(command.BusinessRegNo)
                || string.IsNullOrWhiteSpace(command.CidaGrade)
                || string.IsNullOrWhiteSpace(command.LocationSummary)
                || string.IsNullOrWhiteSpace(command.HeadOfficeAddress)))
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Fail(OnboardingRejection.MissingFields, "All contractor organisation registration fields are required.");
        }

        var subjectExists = await dbContext.Set<UserExternalIdentity>()
            .AsNoTracking()
            .AnyAsync(
                link => link.Issuer == redeemedAttempt.VerifiedIssuer && link.Subject == redeemedAttempt.VerifiedSubject,
                cancellationToken);
        if (subjectExists)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Fail(OnboardingRejection.DuplicateSubject, "Google identity is already registered.");
        }

        var emailInUse = await dbContext.Users
            .AsNoTracking()
            .AnyAsync(user => user.Email.ToLower() == normalizedEmail.ToLowerInvariant(), cancellationToken);
        if (emailInUse)
        {
            if (transaction is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return Fail(OnboardingRejection.EmailCollision, "Email belongs to an existing unlinked account.");
        }

        if (isContractor)
        {
            var normalizedBrn = command.BusinessRegNo!.Trim();
            var brnExists = await dbContext.Organisations
                .AsNoTracking()
                .AnyAsync(org => org.BusinessRegNo == normalizedBrn, cancellationToken);
            if (brnExists)
            {
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return Fail(OnboardingRejection.DuplicateOrganisation, "Business registration number already exists.");
            }
        }

        var canonicalCategory = isContractor ? AccountCategories.ContractorPm : AccountCategories.ProjectOwner;
        var user = new User
        {
            Id = "usr_" + Guid.NewGuid().ToString("N"),
            FullName = command.FullName.Trim(),
            Email = normalizedEmail,
            Phone = command.Phone.Trim(),
            PasswordHash = passwordHash,
            MustChangePassword = false,
            AccountCategory = canonicalCategory,
            AccountState = AccountStates.Active,
            OrganisationId = null,
            RegisteredAt = command.Now,
            LastLoginAt = command.Now,
            TokenVersion = 1
        };

        dbContext.Users.Add(user);
        await dbContext.SaveChangesAsync(cancellationToken);

        Organisation? organisation = null;
        if (isContractor)
        {
            organisation = new Organisation
            {
                Id = "org_" + Guid.NewGuid().ToString("N"),
                OwnerPmUserId = user.Id,
                LegalName = command.LegalName!.Trim(),
                TradingName = command.TradingName!.Trim(),
                BusinessRegNo = command.BusinessRegNo!.Trim(),
                CidaGrade = command.CidaGrade!.Trim(),
                LocationSummary = command.LocationSummary!.Trim(),
                HeadOfficeAddress = command.HeadOfficeAddress!.Trim(),
                ServiceCategories = [],
                ServiceDistricts = [],
                VerificationState = CompanyVerificationStatus.PendingReview.ToString(),
                CreatedAt = command.Now
            };
            dbContext.Organisations.Add(organisation);
            await dbContext.SaveChangesAsync(cancellationToken);

            user.OrganisationId = organisation.Id;
            dbContext.Set<OrganisationMembership>().Add(new OrganisationMembership
            {
                Id = "mem_" + Guid.NewGuid().ToString("N"),
                OrgId = organisation.Id,
                UserId = user.Id,
                MembershipRole = AccountCategories.ContractorPm,
                Status = "Active",
                JoinedAt = command.Now,
                CreatedAt = command.Now
            });
        }

        dbContext.Set<UserExternalIdentity>().Add(new UserExternalIdentity
        {
            Id = "idn_" + Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            ProviderCode = "google",
            Issuer = redeemedAttempt.VerifiedIssuer,
            Subject = redeemedAttempt.VerifiedSubject,
            EmailAtLink = redeemedAttempt.VerifiedEmail,
            LinkMethod = "oidc_onboarding",
            LinkedAt = command.Now,
            LinkStatus = "Active"
        });

        await dbContext.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        var session = await sessionCreator.CreateSessionAsync(
            new TrustedSessionCreationCommand(user.Id, redeemedAttempt.ClientPlatform, command.Now),
            cancellationToken);

        return new CompleteGoogleOnboardingOutcome(true, OnboardingRejection.None, user, organisation, session, null);
    }

    private static string NormalizeWireCategory(string value) => value.Trim() switch
    {
        "OWNER" or "ProjectOwner" or "Owner" => GoogleWireCategories.Owner,
        "CONTRACTOR_PM" or "ContractorPM" or "ContractorPm" => GoogleWireCategories.ContractorPm,
        _ => value.Trim()
    };

    private static CompleteGoogleOnboardingOutcome Fail(OnboardingRejection rejection, string detail) =>
        new(false, rejection, null, null, null, detail);
}
