using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Domain.Tests;

public class PrivateInvitationRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Today = new(2026, 11, 25);

    [Fact]
    public void Verified_firm_is_eligible_and_a_past_licence_date_is_not()
    {
        Assert.True(PrivateInvitationRules.IsEligible(Firm("org_a", "Verified"), Today));
        Assert.True(PrivateInvitationRules.IsEligible(Firm("org_a", "Verified", Today), Today));
        Assert.False(PrivateInvitationRules.IsEligible(Firm("org_a", "Verified", Today.AddDays(-1)), Today));
    }

    [Theory]
    [InlineData("Unverified")]
    [InlineData("PendingReview")]
    [InlineData("NeedsInformation")]
    [InlineData("Rejected")]
    [InlineData("Expired")]
    [InlineData("Revoked")]
    public void Only_the_verified_state_is_eligible(string state)
    {
        Assert.False(PrivateInvitationRules.IsEligible(Firm("org_a", state), Today));
    }

    [Fact]
    public void Directory_returns_verified_public_cards_for_the_approved_filters()
    {
        var firms = new[]
        {
            Firm("org_a", "Verified", districts: ["Colombo"], categories: ["Residential"], grade: "CIDA C1"),
            Firm("org_b", "Verified", districts: ["Kandy"], categories: ["Commercial"], grade: "CIDA C2"),
            Firm("org_c", "PendingReview", districts: ["Colombo"], categories: ["Residential"], grade: "CIDA C1")
        };

        var found = PrivateInvitationRules.Search(
            firms,
            new ContractorDirectoryFilter("Colombo", "CIDA C1", "Residential"),
            Today);

        var card = Assert.Single(found.Directory!);
        Assert.Equal("org_a", card.OrganisationId);
        Assert.Equal("Trade org_a", card.TradingName);
        Assert.DoesNotContain(
            typeof(ContractorPublicCard).GetProperties(),
            property => property.Name is "BusinessRegNo" or "HeadOfficeAddress" or "OwnerPmUserId" or "LegalName");
    }

    [Theory]
    [InlineData(InvitationKinds.DirectQuotation, 1)]
    [InlineData(InvitationKinds.Competitive, 2)]
    [InlineData(InvitationKinds.Competitive, 3)]
    public void Approved_firm_counts_create_invited_rows_without_acceptance_or_a_quotation(string kind, int count)
    {
        var project = Draft();
        var firms = Enumerable.Range(1, count).Select(index => Firm($"org_{index}", "Verified")).ToArray();
        var issued = PrivateInvitationRules.Issue(
            Owner(),
            project,
            firms,
            [],
            Input(kind, firms.Select(firm => firm.Id).ToArray()),
            new SequenceIds(),
            Now);

        Assert.True(issued.Succeeded);
        Assert.Equal(project.Id, issued.Round!.ProjectId);
        Assert.Equal("Draft", project.Status);
        Assert.False(issued.Round.TargetBudgetDisclosed);
        Assert.Equal(count, issued.Invitations!.Count);
        Assert.All(issued.Invitations, invitation =>
        {
            Assert.Equal(project.Id, invitation.ProjectId);
            Assert.Equal(InvitationStatuses.Invited, invitation.Status);
            Assert.Null(invitation.AcceptedAt);
            Assert.Null(invitation.SubmittedQuotationId);
            Assert.Null(invitation.ResponseDueAt);
        });
    }

    [Theory]
    [InlineData(InvitationKinds.DirectQuotation, 0)]
    [InlineData(InvitationKinds.DirectQuotation, 2)]
    [InlineData(InvitationKinds.Competitive, 1)]
    [InlineData(InvitationKinds.Competitive, 4)]
    public void Firm_counts_outside_the_approved_limits_are_rejected(string kind, int count)
    {
        var firms = Enumerable.Range(1, count).Select(index => Firm($"org_{index}", "Verified")).ToArray();
        var issued = PrivateInvitationRules.Issue(
            Owner(),
            Draft(),
            firms,
            [],
            Input(kind, firms.Select(firm => firm.Id).ToArray()),
            new ThrowingIds(),
            Now);

        Assert.Equal(InvitationFailures.FirmCountRejected, issued.Failure);
        Assert.Null(issued.Invitations);
    }

    [Fact]
    public void Duplicate_missing_and_ineligible_firms_are_rejected_before_ids_are_allocated()
    {
        var project = Draft();
        var verified = Firm("org_a", "Verified");
        var pending = Firm("org_b", "PendingReview");
        var existing = Invitation(project.Id, "org_a");

        var duplicate = PrivateInvitationRules.Issue(
            Owner(), project, [verified], [], Input(InvitationKinds.DirectQuotation, ["org_a", "org_a"]), new ThrowingIds(), Now);
        var already = PrivateInvitationRules.Issue(
            Owner(), project, [verified], [existing], Input(InvitationKinds.DirectQuotation, ["org_a"]), new ThrowingIds(), Now);
        var missing = PrivateInvitationRules.Issue(
            Owner(), project, [], [], Input(InvitationKinds.DirectQuotation, ["org_missing"]), new ThrowingIds(), Now);
        var ineligible = PrivateInvitationRules.Issue(
            Owner(), project, [pending], [], Input(InvitationKinds.DirectQuotation, ["org_b"]), new ThrowingIds(), Now);

        Assert.Equal(InvitationFailures.DuplicateFirm, duplicate.Failure);
        Assert.Equal(InvitationFailures.DuplicateFirm, already.Failure);
        Assert.Equal(InvitationFailures.FirmNotFound, missing.Failure);
        Assert.Equal(InvitationFailures.FirmIneligible, ineligible.Failure);
        Assert.Null(already.Invitations);
        Assert.DoesNotContain("Secret title", already.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Foreign_owner_wrong_role_and_client_identity_cannot_issue()
    {
        var project = Draft();
        var firm = Firm("org_a", "Verified");
        var input = Input(InvitationKinds.DirectQuotation, ["org_a"]);

        var foreign = PrivateInvitationRules.Issue(Owner("usr_other"), project, [firm], [], input, new ThrowingIds(), Now);
        var contractor = PrivateInvitationRules.Issue(Contractor(), project, [firm], [], input, new ThrowingIds(), Now);
        var anonymous = PrivateInvitationRules.Issue(
            new InvitationActor(null, null, false), project, [firm], [], input, new ThrowingIds(), Now);
        var clientOwner = PrivateInvitationRules.Issue(
            Owner(), project, [firm], [], input with { ClientSuppliedOwnerUserId = "usr_owner_a" }, new ThrowingIds(), Now);
        var active = PrivateInvitationRules.Issue(
            Owner(), Copy(project, "Active"), [firm], [], input, new ThrowingIds(), Now);

        Assert.Equal(InvitationFailures.NotOwner, foreign.Failure);
        Assert.Equal(InvitationFailures.WrongRole, contractor.Failure);
        Assert.Equal(InvitationFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(InvitationFailures.ClientOwnerRejected, clientOwner.Failure);
        Assert.Equal(InvitationFailures.NotDraft, active.Failure);
        Assert.Null(foreign.Invitations);
        Assert.DoesNotContain("Secret title", foreign.Message, StringComparison.Ordinal);
        Assert.Equal("Draft", project.Status);
    }

    [Fact]
    public void A_contractor_sees_only_its_own_invitation()
    {
        var own = Invitation("prj_1", "org_a");
        var other = Invitation("prj_1", "org_b");
        other.Id = "tin_secret";
        var memberships = new[] { Membership("usr_pm", "org_a", "Active", AccountCategories.ContractorPm) };

        var list = PrivateInvitationRules.ListOwn(Contractor(), "usr_pm", memberships, [own, other]);
        var denied = PrivateInvitationRules.ReadOwn(Contractor(), "usr_pm", memberships, other);
        var supervisor = PrivateInvitationRules.ReadOwn(
            Contractor(),
            "usr_pm",
            [Membership("usr_pm", "org_b", "Active", AccountCategories.SiteSupervisor)],
            other);

        Assert.Equal(["org_a"], list.Invitations!.Select(invitation => invitation.OrgId).ToArray());
        Assert.Equal(InvitationFailures.NotFound, denied.Failure);
        Assert.Null(denied.Invitations);
        Assert.DoesNotContain("tin_secret", denied.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org_b", denied.Message, StringComparison.Ordinal);
        Assert.Equal(InvitationFailures.NotFound, supervisor.Failure);
    }

    [Fact]
    public void The_owning_owner_can_read_every_invitation_on_the_project()
    {
        var project = Draft();
        var visible = PrivateInvitationRules.ReadForOwner(
            Owner(),
            project,
            [Invitation(project.Id, "org_a"), Invitation(project.Id, "org_b"), Invitation("prj_other", "org_c")]);

        Assert.Equal(["org_a", "org_b"], visible.Invitations!.Select(invitation => invitation.OrgId).ToArray());
    }

    [Fact]
    public void A_supplied_deadline_is_stored_and_does_not_change_eligibility()
    {
        var firm = Firm("org_a", "Verified", Today);
        var issued = PrivateInvitationRules.Issue(
            Owner(),
            Draft(),
            [firm],
            [],
            Input(InvitationKinds.DirectQuotation, ["org_a"]) with { SubmissionDeadline = Today.AddDays(-1) },
            new SequenceIds(),
            Now);

        Assert.Equal(Today.AddDays(-1), issued.Invitations!.Single().SubmissionDeadline);
        Assert.True(PrivateInvitationRules.IsEligible(firm, Today));
    }

    [Fact]
    public void Accept_and_decline_keep_identity_and_do_not_submit_a_quotation()
    {
        var invitation = Invitation("prj_owned", "org_a");
        var memberships = new[] { Membership("usr_pm", "org_a", "Active", AccountCategories.ContractorPm) };
        var accepted = PrivateInvitationRules.Respond(
            Contractor(),
            "usr_pm",
            memberships,
            invitation,
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null),
            Now);
        var declined = PrivateInvitationRules.Respond(
            Contractor(),
            "usr_pm",
            memberships,
            invitation,
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Decline, "Capacity is full", null),
            Now);
        var blank = PrivateInvitationRules.Respond(
            Contractor(),
            "usr_pm",
            memberships,
            invitation,
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Decline, "  ", null),
            Now);
        var acceptedInvitation = Assert.Single(accepted.Invitations!);
        var declinedInvitation = Assert.Single(declined.Invitations!);
        var repeated = PrivateInvitationRules.Respond(
            Contractor(),
            "usr_pm",
            memberships,
            acceptedInvitation,
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Decline, "Too late", null),
            Now);

        Assert.Equal("Accepted", acceptedInvitation.Status);
        Assert.Null(acceptedInvitation.SubmittedQuotationId);
        Assert.Equal("Invited", invitation.Status);
        Assert.Equal("Declined", declinedInvitation.Status);
        Assert.Equal("Capacity is full", declinedInvitation.DeclinedReason);
        Assert.Null(declinedInvitation.AcceptedAt);
        Assert.Equal(invitation.ProjectId, declinedInvitation.ProjectId);
        Assert.Equal(invitation.TenderRoundId, declinedInvitation.TenderRoundId);
        Assert.Equal(InvitationFailures.InvalidMetadata, blank.Failure);
        Assert.Equal(InvitationFailures.InvalidTransition, repeated.Failure);
    }

    [Fact]
    public void An_uninvited_pm_cannot_read_the_tender_file_reference()
    {
        var invitation = Invitation("prj_owned", "org_a");
        var document = new TenderInvitationDocument
        {
            Id = "doc_secret",
            TenderInvitationId = invitation.Id,
            ProjectAttachmentId = "att_secret",
            SharedAt = Now,
            CreatedByUserId = "usr_owner_a"
        };
        var denied = PrivateInvitationRules.ReadSharedDocument(
            Contractor(),
            "usr_pm",
            [Membership("usr_pm", "org_b", "Active", AccountCategories.ContractorPm)],
            invitation,
            document);

        Assert.Equal(InvitationFailures.NotFound, denied.Failure);
        Assert.Null(denied.Document);
        Assert.DoesNotContain("att_secret", denied.Message, StringComparison.Ordinal);
    }

    private static InvitationIssueInput Input(string kind, IReadOnlyList<string> orgIds) =>
        new("prj_owned", kind, orgIds, new DateOnly(2026, 12, 15), null, null);

    private static InvitationActor Owner(string userId = "usr_owner_a") =>
        new(userId, AccountCategories.ProjectOwner, true);

    private static InvitationActor Contractor() =>
        new("usr_pm", AccountCategories.ContractorPm, true);

    private static Project Draft() => new()
    {
        Id = "prj_owned",
        OwnerUserId = "usr_owner_a",
        Title = "Secret title",
        ProjectCode = "code",
        ProjectType = "Residential",
        Location = "Colombo 07",
        District = "Colombo",
        Status = "Draft",
        OriginType = "OwnerCreated",
        CreatedAt = Now,
        UpdatedAt = Now
    };

    private static Project Copy(Project project, string status) => new()
    {
        Id = project.Id,
        OwnerUserId = project.OwnerUserId,
        Title = project.Title,
        ProjectCode = project.ProjectCode,
        ProjectType = project.ProjectType,
        Location = project.Location,
        District = project.District,
        Status = status,
        OriginType = project.OriginType,
        CreatedAt = project.CreatedAt,
        UpdatedAt = project.UpdatedAt
    };

    private static Organisation Firm(
        string id,
        string state,
        DateOnly? expires = null,
        IReadOnlyList<string>? districts = null,
        IReadOnlyList<string>? categories = null,
        string grade = "CIDA C1") => new()
    {
        Id = id,
        OwnerPmUserId = "usr_hidden",
        LegalName = "Legal " + id,
        TradingName = "Trade " + id,
        BusinessRegNo = "PV-" + id,
        CidaGrade = grade,
        LocationSummary = "Colombo",
        HeadOfficeAddress = "Hidden address",
        ServiceCategories = categories?.ToList() ?? ["Residential"],
        ServiceDistricts = districts?.ToList() ?? ["Colombo"],
        VerificationState = state,
        VerificationExpiresAt = expires,
        CreatedAt = Now
    };

    private static TenderInvitation Invitation(string projectId, string orgId) => new()
    {
        Id = "tin_" + orgId,
        ProjectId = projectId,
        OrgId = orgId,
        InvitedByUserId = "usr_owner_a",
        TenderTitle = "Secret title",
        TenderRefNo = "tnd_" + orgId,
        Status = InvitationStatuses.Invited,
        SubmissionDeadline = new DateOnly(2026, 12, 15),
        CreatedAt = Now,
        UpdatedAt = Now,
        TenderRoundId = "rnd_1"
    };

    private static OrganisationMembership Membership(string userId, string orgId, string status, string role) => new()
    {
        Id = "mem_" + orgId,
        OrgId = orgId,
        UserId = userId,
        MembershipRole = role,
        Status = status,
        CreatedAt = Now
    };

    private sealed class SequenceIds : IPrivateInvitationIdGenerator
    {
        private int count;

        public string NewRoundId() => "rnd_" + (++count).ToString("x32");

        public string NewInvitationId() => "tin_" + (++count).ToString("x32");

        public string NewTenderRef() => "tnd_" + (++count).ToString("x32");
    }

    private sealed class ThrowingIds : IPrivateInvitationIdGenerator
    {
        public string NewRoundId() => throw new InvalidOperationException("Id allocated.");

        public string NewInvitationId() => throw new InvalidOperationException("Id allocated.");

        public string NewTenderRef() => throw new InvalidOperationException("Id allocated.");
    }
}
