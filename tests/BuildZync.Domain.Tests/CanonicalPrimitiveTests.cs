using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Domain.Tests;

public class CanonicalPrimitiveTests
{
    [Fact]
    public void Money_wire_round_trips_minor_units_and_rejects_decimal_points()
    {
        Assert.True(LkrMinorUnits.TryParseWire("123456", out var amount, out var error));
        Assert.Null(error);
        Assert.Equal(123456, amount.Value);
        Assert.Equal("123456", amount.ToWireString());
        Assert.Equal("0", LkrMinorUnits.FromMinorUnits(0).ToWireString());

        Assert.False(LkrMinorUnits.TryParseWire(null, out _, out error));
        Assert.Contains("unpriced", error, StringComparison.Ordinal);
        Assert.False(LkrMinorUnits.TryParseWire("1234.56", out _, out _));
        Assert.False(LkrMinorUnits.TryParseWire("+1", out _, out _));
        Assert.False(LkrMinorUnits.TryParseWire("01", out _, out _));
        Assert.True(LkrMinorUnits.TryParseWire("-123456", out var negative, out _));
        Assert.Equal("-123456", negative.ToWireString());
        Assert.False(LkrMinorUnits.TryParseNonNegativeWire("-1", out _, out var negativeError));
        Assert.Contains("non-negative", negativeError, StringComparison.Ordinal);
        Assert.True(LkrMinorUnits.TryParseNonNegativeWire("0", out var zero, out _));
        Assert.Equal(0, zero.Value);
        Assert.False(LkrMinorUnits.TryParseWire("9223372036854775808", out _, out var overflow));
        Assert.Contains("64-bit", overflow, StringComparison.Ordinal);
    }

    [Fact]
    public void Record_version_starts_at_one_and_advances_only_in_application_code()
    {
        Assert.Equal(2, RecordVersion.RequireNext(RecordVersion.Initial));
        Assert.Throws<InvalidOperationException>(() => RecordVersion.RequireNext(0));
        Assert.Throws<OverflowException>(() => RecordVersion.RequireNext(long.MaxValue));
        Assert.True(RecordVersion.IsCurrent(4, 4));
        Assert.False(RecordVersion.IsCurrent(4, 5));
        Assert.Throws<InvalidOperationException>(() => RecordVersion.RequireCurrent(4, 5));
    }

    [Fact]
    public void Project_id_email_and_google_link_rules_stay_separate()
    {
        ProjectIdentity.RequireUnchanged("project-1", "project-1");
        Assert.Throws<InvalidOperationException>(() => ProjectIdentity.RequireUnchanged("project-1", "project-2"));
        UserIdentity.RequireUnchanged("user-1", "user-1");
        Assert.Throws<InvalidOperationException>(() => UserIdentity.RequireUnchanged("user-1", "user-2"));
        OrganisationIdentity.RequireUnchanged("org-1", "org-1");
        Assert.Throws<InvalidOperationException>(() => OrganisationIdentity.RequireUnchanged("org-1", "org-2"));

        Assert.True(IdentityUniqueness.SameCredentialEmail("owner@example.com", "owner@example.com"));
        Assert.False(IdentityUniqueness.SameCredentialEmail("owner@example.com", "Owner@example.com"));
        Assert.True(IdentityUniqueness.SameGoogleLink("https://accounts.google.com", "subject-a", "https://accounts.google.com", "subject-a"));
        Assert.False(IdentityUniqueness.SameGoogleLink("https://accounts.google.com", "subject-a", "https://accounts.google.com", "subject-b"));
        Assert.False(IdentityUniqueness.EmailAloneMergesAccounts());
        Assert.False(IdentityUniqueness.ExternalSubjectIsCanonicalUserId);
    }

    [Fact]
    public void Membership_verification_and_project_status_are_not_collapsed()
    {
        Assert.False(TenancyBoundary.OrganisationMembershipGrantsProjectAccess);
        Assert.False(TenancyBoundary.AccountStateIsCompanyVerification);
        Assert.False(TenancyBoundary.MembershipRoleIsAccountCategory);
        Assert.False(TenancyBoundary.GoogleSignInCreatesSiteSupervisor);
        Assert.True(TenancyBoundary.SameOrganisation("org-1", "org-1"));
        Assert.False(TenancyBoundary.SameOrganisation("org-1", "org-2"));
        Assert.False(TenancyBoundary.CanUseOrganisation("org-1", "org-2"));
        Assert.False(TenancyBoundary.SameOrganisation(null, null));

        var unchanged = ProjectLifecycleBoundary.Evaluate("Draft", "Draft");
        Assert.True(unchanged.Allowed);
        Assert.False(unchanged.Changed);

        var changed = ProjectLifecycleBoundary.Evaluate("Draft", "ACTIVE");
        Assert.False(changed.Allowed);
        Assert.Equal("OPEN_POLICY", ProjectLifecycleBoundary.Maturity);

        var missing = ProjectLifecycleBoundary.Evaluate("Draft", " ");
        Assert.False(missing.Allowed);

        Assert.False(ProjectLifecycleBoundary.EvaluateActivation(ProjectActivationCause.InvitationAccepted).Allowed);
        Assert.False(ProjectLifecycleBoundary.EvaluateActivation(ProjectActivationCause.QuotationSelected).Allowed);
        Assert.False(ProjectLifecycleBoundary.EvaluateActivation(ProjectActivationCause.OnePartyAgreementConfirmed).Allowed);
        var bothConfirmed = ProjectLifecycleBoundary.EvaluateActivation(ProjectActivationCause.BothPartiesConfirmedSameVersion);
        Assert.False(bothConfirmed.Allowed);
        Assert.Contains("OPEN_POLICY", bothConfirmed.Reason, StringComparison.Ordinal);
    }
}
