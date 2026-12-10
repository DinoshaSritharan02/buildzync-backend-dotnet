namespace BuildZync.Domain.Modules.Shared;

public static class ProjectIdentity
{
    public static void RequireUnchanged(string persistedId, string proposedId) =>
        StableIdentifier.RequireUnchanged("project", persistedId, proposedId);
}

public static class UserIdentity
{
    public static void RequireUnchanged(string persistedId, string proposedId) =>
        StableIdentifier.RequireUnchanged("user", persistedId, proposedId);
}

public static class OrganisationIdentity
{
    public static void RequireUnchanged(string persistedId, string proposedId) =>
        StableIdentifier.RequireUnchanged("organisation", persistedId, proposedId);
}

public static class StableIdentifier
{
    public static void RequireUnchanged(string kind, string persistedId, string proposedId)
    {
        if (string.IsNullOrWhiteSpace(persistedId) || string.IsNullOrWhiteSpace(proposedId))
        {
            throw new InvalidOperationException($"A {kind} id is required.");
        }

        if (!string.Equals(persistedId, proposedId, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A {kind} id remains stable for the life of the record.");
        }
    }
}

public static class IdentityUniqueness
{
    public static bool SameCredentialEmail(string left, string right) =>
        string.Equals(left, right, StringComparison.Ordinal);

    public static bool SameGoogleLink(string issuer, string subject, string otherIssuer, string otherSubject) =>
        string.Equals(issuer, otherIssuer, StringComparison.Ordinal)
        && string.Equals(subject, otherSubject, StringComparison.Ordinal);

    public static bool EmailAloneMergesAccounts() => false;

    public static bool ExternalSubjectIsCanonicalUserId => false;
}

public static class TenancyBoundary
{
    public static bool OrganisationMembershipGrantsProjectAccess => false;

    public static bool AccountStateIsCompanyVerification => false;

    public static bool MembershipRoleIsAccountCategory => false;

    public static bool GoogleSignInCreatesSiteSupervisor => false;

    public static bool SameOrganisation(string? actorOrganisationId, string? targetOrganisationId) =>
        !string.IsNullOrWhiteSpace(actorOrganisationId)
        && string.Equals(actorOrganisationId, targetOrganisationId, StringComparison.Ordinal);

    public static bool CanUseOrganisation(string? actorOrganisationId, string? targetOrganisationId) =>
        SameOrganisation(actorOrganisationId, targetOrganisationId);
}

public readonly record struct ProjectTransitionDecision(bool Allowed, bool Changed, string Reason)
{
    public static ProjectTransitionDecision Unchanged() => new(true, false, "The status is unchanged.");

    public static ProjectTransitionDecision Invalid(string reason) => new(false, false, reason);

    public static ProjectTransitionDecision NotApproved(string reason) => new(false, true, reason);
}

public static class ProjectLifecycleBoundary
{
    public const string Maturity = "OPEN_POLICY";

    public static ProjectTransitionDecision Evaluate(string? currentStatus, string? proposedStatus)
    {
        if (string.IsNullOrWhiteSpace(currentStatus) || string.IsNullOrWhiteSpace(proposedStatus))
        {
            return ProjectTransitionDecision.Invalid("Status values are required. Approved status names remain OPEN_POLICY.");
        }

        if (string.Equals(currentStatus, proposedStatus, StringComparison.Ordinal))
        {
            return ProjectTransitionDecision.Unchanged();
        }

        return ProjectTransitionDecision.NotApproved("No project status transition is approved. OPEN_POLICY.");
    }

    public static ProjectTransitionDecision EvaluateActivation(ProjectActivationCause cause) => cause switch
    {
        ProjectActivationCause.InvitationIssued
            or ProjectActivationCause.InvitationAccepted
            or ProjectActivationCause.QuotationSubmitted
            or ProjectActivationCause.QuotationSelected
            or ProjectActivationCause.OnePartyAgreementConfirmed =>
            ProjectTransitionDecision.NotApproved("This event does not activate a project."),
        ProjectActivationCause.BothPartiesConfirmedSameVersion =>
            ProjectTransitionDecision.NotApproved("Both confirmations are required, but legal evidence and the status value remain OPEN_POLICY. Activation is not performed."),
        _ => ProjectTransitionDecision.Invalid("The activation cause is not recognised.")
    };
}

public enum ProjectActivationCause
{
    InvitationIssued,
    InvitationAccepted,
    QuotationSubmitted,
    QuotationSelected,
    OnePartyAgreementConfirmed,
    BothPartiesConfirmedSameVersion
}
