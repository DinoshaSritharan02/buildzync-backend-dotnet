using BuildZync.Application.Identity.GoogleOidc;
using BuildZync.Domain.Modules.AdminGovernance;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;

namespace BuildZync.Application.Identity.Onboarding;

public static class OnboardingProductionGate
{
    public static readonly bool ProfileSchemaApproved = false;

    public static string Blocker =>
        "Onboarding ticket lifetime and open profile or firmRegistration schemas are OPEN_POLICY. No production route is exposed.";
}

public static class OnboardingMembershipAssignment
{
    public const string VocabularyStatus = "OPEN_POLICY";

    public const string RegisteringMemberRole = "RegisteringMember";

    public const string AssignedStatus = "Assigned";
}

public sealed record OwnerOnboardingCommand(
    GoogleOnboardingTicket Ticket,
    string FullName,
    string Email,
    string Phone,
    DateTimeOffset Now);

public sealed record ContractorOnboardingCommand(
    GoogleOnboardingTicket Ticket,
    string FullName,
    string Email,
    string Phone,
    string LegalName,
    string TradingName,
    string BusinessRegNo,
    string CidaGrade,
    string LocationSummary,
    string HeadOfficeAddress,
    DateTimeOffset Now);

public enum OnboardingRejection
{
    None,
    ExpiredTicket,
    ReplayedTicket,
    CategoryRejected,
    DuplicateSubject,
    EmailCollision,
    MissingFields,
    DuplicateOrganisation,
    ClientRoleRejected
}

public sealed record OnboardingResult(
    bool Created,
    OnboardingRejection Rejection,
    User? User,
    Organisation? Organisation,
    OrganisationMembership? Membership,
    bool SessionIssued,
    bool OrganisationVerified,
    bool ProjectAccessGranted);

public interface IOnboardingDirectory
{
    bool EmailBelongsToOtherSubject(string email, string issuer, string subject);

    bool SubjectExists(string issuer, string subject);

    bool BusinessRegNoExists(string businessRegNo);

    bool TryConsumeTicket(string ticketId);

    void Save(User user, UserExternalIdentity link, Organisation? organisation, OrganisationMembership? membership);
}

public static class OnboardingService
{
    public static OnboardingResult CompleteOwner(OwnerOnboardingCommand command, IOnboardingDirectory directory)
    {
        var gate = Gate(command.Ticket, GoogleWireCategories.Owner, command.Now, command.FullName, command.Email, command.Phone);
        if (gate is not null)
        {
            return gate;
        }

        if (!directory.TryConsumeTicket(command.Ticket.TicketId))
        {
            return Reject(OnboardingRejection.ReplayedTicket);
        }

        var conflict = IdentityConflict(command.Ticket, command.Email, directory);
        if (conflict is not null)
        {
            return conflict;
        }

        var user = NewUser(command.FullName, command.Email, command.Phone, AccountCategories.ProjectOwner, null, command.Now);
        directory.Save(user, Link(user, command.Ticket, command.Now), null, null);
        return Created(user, null, null);
    }

    public static OnboardingResult CompleteContractor(ContractorOnboardingCommand command, IOnboardingDirectory directory)
    {
        var gate = Gate(command.Ticket, GoogleWireCategories.ContractorPm, command.Now, command.FullName, command.Email, command.Phone);
        if (gate is not null)
        {
            return gate;
        }

        if (Missing(command.LegalName, command.TradingName, command.BusinessRegNo, command.CidaGrade, command.LocationSummary, command.HeadOfficeAddress))
        {
            return Reject(OnboardingRejection.MissingFields);
        }

        if (directory.BusinessRegNoExists(command.BusinessRegNo))
        {
            return Reject(OnboardingRejection.DuplicateOrganisation);
        }

        if (!directory.TryConsumeTicket(command.Ticket.TicketId))
        {
            return Reject(OnboardingRejection.ReplayedTicket);
        }

        var conflict = IdentityConflict(command.Ticket, command.Email, directory);
        if (conflict is not null)
        {
            return conflict;
        }

        var user = NewUser(command.FullName, command.Email, command.Phone, AccountCategories.ContractorPm, null, command.Now);
        var organisation = new Organisation
        {
            Id = "org_" + Guid.NewGuid().ToString("N"),
            OwnerPmUserId = user.Id,
            LegalName = command.LegalName.Trim(),
            TradingName = command.TradingName.Trim(),
            BusinessRegNo = command.BusinessRegNo.Trim(),
            CidaGrade = command.CidaGrade.Trim(),
            LocationSummary = command.LocationSummary.Trim(),
            HeadOfficeAddress = command.HeadOfficeAddress.Trim(),
            ServiceCategories = [],
            ServiceDistricts = [],
            VerificationState = CompanyVerificationStatus.PendingReview.ToString(),
            CreatedAt = command.Now
        };
        user.OrganisationId = organisation.Id;
        var membership = new OrganisationMembership
        {
            Id = "mem_" + Guid.NewGuid().ToString("N"),
            OrgId = organisation.Id,
            UserId = user.Id,
            MembershipRole = OnboardingMembershipAssignment.RegisteringMemberRole,
            Status = OnboardingMembershipAssignment.AssignedStatus,
            JoinedAt = command.Now,
            CreatedAt = command.Now
        };
        directory.Save(user, Link(user, command.Ticket, command.Now), organisation, membership);
        return Created(user, organisation, membership);
    }

    public static OnboardingResult RejectClientRole(string? clientRole) =>
        string.IsNullOrWhiteSpace(clientRole)
            ? Reject(OnboardingRejection.None)
            : Reject(OnboardingRejection.ClientRoleRejected);

    private static OnboardingResult? Gate(
        GoogleOnboardingTicket ticket,
        string expectedCategory,
        DateTimeOffset now,
        string fullName,
        string email,
        string phone)
    {
        if (GoogleAuthenticationRules.IsAdminCategory(ticket.RequestedCategory)
            || GoogleAuthenticationRules.IsSupervisorSelfRegistration(ticket.RequestedCategory)
            || !string.Equals(ticket.RequestedCategory, expectedCategory, StringComparison.Ordinal))
        {
            return Reject(OnboardingRejection.CategoryRejected);
        }

        if (ticket.ExpiresAt <= now)
        {
            return Reject(OnboardingRejection.ExpiredTicket);
        }

        if (Missing(fullName, email, phone))
        {
            return Reject(OnboardingRejection.MissingFields);
        }

        if (ticket.EmailAtProof is not null
            && !string.Equals(ticket.EmailAtProof, email.Trim(), StringComparison.Ordinal))
        {
            return Reject(OnboardingRejection.EmailCollision);
        }

        return null;
    }

    private static OnboardingResult? IdentityConflict(GoogleOnboardingTicket ticket, string email, IOnboardingDirectory directory)
    {
        if (directory.SubjectExists(ticket.Issuer, ticket.Subject))
        {
            return Reject(OnboardingRejection.DuplicateSubject);
        }

        if (directory.EmailBelongsToOtherSubject(email.Trim(), ticket.Issuer, ticket.Subject))
        {
            return Reject(OnboardingRejection.EmailCollision);
        }

        return null;
    }

    private static User NewUser(string fullName, string email, string phone, string category, string? organisationId, DateTimeOffset now) =>
        new()
        {
            Id = "usr_" + Guid.NewGuid().ToString("N"),
            FullName = fullName.Trim(),
            Email = email.Trim(),
            Phone = phone.Trim(),
            AccountCategory = category,
            AccountState = AccountStates.Pending,
            OrganisationId = organisationId,
            RegisteredAt = now,
            TokenVersion = 1
        };

    private static UserExternalIdentity Link(User user, GoogleOnboardingTicket ticket, DateTimeOffset now) =>
        new()
        {
            Id = "idn_" + Guid.NewGuid().ToString("N"),
            UserId = user.Id,
            ProviderCode = "google",
            Issuer = ticket.Issuer,
            Subject = ticket.Subject,
            EmailAtLink = ticket.EmailAtProof,
            LinkMethod = "oidc_onboarding",
            LinkedAt = now,
            LinkStatus = "Active"
        };

    private static OnboardingResult Created(User user, Organisation? organisation, OrganisationMembership? membership) =>
        new(true, OnboardingRejection.None, user, organisation, membership, false, false, false);

    private static OnboardingResult Reject(OnboardingRejection rejection) =>
        new(false, rejection, null, null, null, false, false, false);

    private static bool Missing(params string?[] values) =>
        values.Any(string.IsNullOrWhiteSpace);
}
