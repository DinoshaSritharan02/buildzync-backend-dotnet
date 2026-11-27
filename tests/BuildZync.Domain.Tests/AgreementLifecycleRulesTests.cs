using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Tests;

public sealed class AgreementLifecycleRulesTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T08:00:00Z");

    [Fact]
    public void Selection_keeps_the_requested_version_and_does_not_activate()
    {
        var project = Project();
        var invitation = Invitation();
        var older = Quote("qte_v1", 1);
        var newer = Quote("qte_v2", 2);
        var selected = QuotationSelectionRules.Select(
            Owner(), project, invitation, older, [older, newer], null, "rnd_1", "qte_v1", 1, 1, null, Now);

        Assert.True(selected.Succeeded);
        Assert.Equal("qte_v1", selected.Value!.QuotationId);
        Assert.Equal(1, selected.Value.VersionNo);
        Assert.Equal("usr_owner", selected.Value.SelectedByUserId);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, project.Status);
        Assert.False(AgreementLifecyclePolicy.LegalSignatureApproved);
    }

    [Fact]
    public void Selection_rejects_the_wrong_owner_project_firm_draft_and_a_second_quote()
    {
        var project = Project();
        var invitation = Invitation();
        var quote = Quote("qte_v1", 1);
        Assert.Equal(AgreementLifecycleFailures.NotOwner, QuotationSelectionRules.Select(
            Owner("usr_other"), project, invitation, quote, [quote], null, "rnd_1", "qte_v1", 1, 1, null, Now).Failure);
        Assert.Equal(AgreementLifecycleFailures.NotFound, QuotationSelectionRules.Select(
            Owner(), project, invitation, quote, [quote], null, "rnd_other", "qte_v1", 1, 1, null, Now).Failure);
        var foreign = Quote("qte_v1", 1);
        foreign.OrgId = "org_other";
        Assert.Equal(AgreementLifecycleFailures.NotFound, QuotationSelectionRules.Select(
            Owner(), project, invitation, foreign, [foreign], null, "rnd_1", "qte_v1", 1, 1, null, Now).Failure);
        quote.Status = QuotationStatuses.Draft;
        quote.SubmittedAt = null;
        Assert.Equal(AgreementLifecycleFailures.NotSubmitted, QuotationSelectionRules.Select(
            Owner(), project, invitation, quote, [quote], null, "rnd_1", "qte_v1", 1, 1, null, Now).Failure);

        var submitted = Quote("qte_v1", 1);
        var first = QuotationSelectionRules.Select(
            Owner(), project, invitation, submitted, [submitted], null, "rnd_1", "qte_v1", 1, 1, null, Now).Value!;
        var draft = AgreementConfirmationRules.Draft(first, "agr_1", 1000).Value!;
        var other = Quote("qte_v2", 2);
        Assert.Equal(AgreementLifecycleFailures.DuplicateSelection, QuotationSelectionRules.Select(
            Owner(), project, invitation, other, [submitted, other], draft, "rnd_1", "qte_v2", 2, 1, null, Now).Failure);
        Assert.Equal(AgreementLifecycleFailures.StaleVersion, QuotationSelectionRules.Select(
            Owner(), project, invitation, submitted, [submitted], null, "rnd_1", "qte_v1", 9, 1, null, Now).Failure);
        Assert.Equal(AgreementLifecycleFailures.StaleVersion, QuotationSelectionRules.Select(
            Owner(), project, invitation, submitted, [submitted], null, "rnd_1", "qte_v1", 1, 4, null, Now).Failure);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, project.Status);
    }

    [Fact]
    public void Confirmation_requires_the_same_version_and_a_revision_clears_it()
    {
        var selected = Select();
        var draft = AgreementConfirmationRules.Draft(selected, "agr_1", 2500).Value!;
        var owner = AgreementConfirmationRules.Confirm(Owner(), draft, 1, draft.Fingerprint, 1, [], null, Now);
        Assert.True(owner.Value!.OwnerConfirmed);
        Assert.False(owner.Value.ContractorConfirmed);
        Assert.Equal("usr_owner", owner.Value.OwnerConfirmedByUserId);

        var replay = AgreementConfirmationRules.Confirm(Owner(), owner.Value, 1, draft.Fingerprint, owner.Value.RowVersion, [], null, Now);
        Assert.True(replay.Succeeded);
        Assert.Equal(owner.Value.RowVersion, replay.Value!.RowVersion);

        var stale = AgreementConfirmationRules.Confirm(Contractor(), owner.Value, 1, "deadbeef", owner.Value.RowVersion, Membership(), null, Now);
        Assert.Equal(AgreementLifecycleFailures.StaleVersion, stale.Failure);

        var both = AgreementConfirmationRules.Confirm(Contractor(), owner.Value, 1, draft.Fingerprint, owner.Value.RowVersion, Membership(), null, Now);
        Assert.True(both.Value!.BothConfirmedSameVersion);

        var revised = AgreementConfirmationRules.Revise(Owner(), both.Value, selected, 2600, both.Value.RowVersion);
        Assert.Equal(2, revised.Value!.Version);
        Assert.False(revised.Value.OwnerConfirmed);
        Assert.False(revised.Value.ContractorConfirmed);
        Assert.NotEqual(draft.Fingerprint, revised.Value.Fingerprint);

        var outdated = AgreementConfirmationRules.Confirm(Owner(), revised.Value, 1, draft.Fingerprint, revised.Value.RowVersion, [], null, Now);
        Assert.Equal(AgreementLifecycleFailures.StaleVersion, outdated.Failure);
        Assert.Equal(AgreementLifecycleFailures.NotFound, AgreementConfirmationRules.Confirm(
            Owner("usr_other"), draft, 1, draft.Fingerprint, 1, [], null, Now).Failure);
        Assert.Equal(AgreementLifecycleFailures.ClientOrganisationRejected, AgreementConfirmationRules.Confirm(
            Owner(), draft, 1, draft.Fingerprint, 1, [], "org_forged", Now).Failure);
    }

    [Fact]
    public void Activation_requires_both_confirmations_and_does_not_emit_a_second_event()
    {
        var selected = Select();
        var draft = AgreementConfirmationRules.Draft(selected, "agr_1", 2500).Value!;
        var project = Project();
        var quote = Quote("qte_v1", 1);
        Assert.Equal(AgreementLifecycleFailures.OneSided, ProjectActivationRules.Evaluate(project, draft, quote, Now).Failure);

        var owner = AgreementConfirmationRules.Confirm(Owner(), draft, 1, draft.Fingerprint, 1, [], null, Now).Value!;
        Assert.Equal(AgreementLifecycleFailures.OneSided, ProjectActivationRules.Evaluate(project, owner, quote, Now).Failure);

        var both = AgreementConfirmationRules.Confirm(Contractor(), owner, 1, draft.Fingerprint, owner.RowVersion, Membership(), null, Now).Value!;
        var ready = ProjectActivationRules.Evaluate(project, both, quote, Now);
        Assert.True(ready.Succeeded);
        Assert.Equal("prj_1", ready.Value!.ProjectId);
        Assert.Equal("act_prj_1_v1", ready.Value.EventId);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, project.Status);
        Assert.Contains("projectId", ProjectActivationEventContract.ConsumerFields);
        Assert.Contains("boqLines", ProjectActivationEventContract.PrivateFields);

        quote.Status = QuotationStatuses.Draft;
        Assert.Equal(AgreementLifecycleFailures.StaleVersion, ProjectActivationRules.Evaluate(project, both, quote, Now).Failure);
        project.Status = AgreementLifecyclePolicy.ActiveStatusLabel;
        quote.Status = QuotationStatuses.Submitted;
        Assert.Equal(AgreementLifecycleFailures.AlreadyActive, ProjectActivationRules.Evaluate(project, both, quote, Now).Failure);
    }

    private static SelectedQuotation Select()
    {
        var quote = Quote("qte_v1", 1);
        return QuotationSelectionRules.Select(
            Owner(), Project(), Invitation(), quote, [quote], null, "rnd_1", "qte_v1", 1, 1, null, Now).Value!;
    }

    [Fact]
    public void Fingerprint_binds_the_selection_identity_and_sum_only()
    {
        var selected = new SelectedQuotation("prj_1", "rnd_1", "tin_1", "qte_v1", 1, "org_a", "usr_owner", Now);
        var hash = AgreementConfirmationRules.Fingerprint(selected, 250_000);
        Assert.Equal(64, hash.Length);
        Assert.Equal(hash, AgreementConfirmationRules.Fingerprint(selected with { SelectedAt = Now.AddHours(3) }, 250_000));
        Assert.NotEqual(hash, AgreementConfirmationRules.Fingerprint(selected, 250_001));
        Assert.NotEqual(hash, AgreementConfirmationRules.Fingerprint(selected with { VersionNo = 2 }, 250_000));
        Assert.False(AgreementLifecyclePolicy.LegalSignatureApproved);
    }

    private static InvitationActor Owner(string userId = "usr_owner") =>
        new(userId, AccountCategories.ProjectOwner, true);

    private static InvitationActor Contractor() =>
        new("usr_pm", AccountCategories.ContractorPm, true);

    private static IReadOnlyList<OrganisationMembership> Membership() =>
    [
        new OrganisationMembership
        {
            Id = "mem_1",
            OrgId = "org_a",
            UserId = "usr_pm",
            MembershipRole = AccountCategories.ContractorPm,
            Status = "Active",
            CreatedAt = Now
        }
    ];

    private static Project Project() => new()
    {
        Id = "prj_1",
        OwnerUserId = "usr_owner",
        Title = "House",
        ProjectCode = new string('a', 32),
        ProjectType = "Residential",
        Location = "Borella",
        District = "Colombo",
        Status = OwnerDraftRules.StoredDraftStatus,
        CreatedAt = Now,
        UpdatedAt = Now,
        RowVersion = 1
    };

    private static TenderInvitation Invitation() => new()
    {
        Id = "tin_1",
        ProjectId = "prj_1",
        OrgId = "org_a",
        InvitedByUserId = "usr_owner",
        TenderTitle = "House",
        TenderRefNo = "tnd_1",
        Status = "Accepted",
        SubmissionDeadline = new DateOnly(2026, 12, 15),
        CreatedAt = Now,
        UpdatedAt = Now,
        TenderRoundId = "rnd_1"
    };

    private static Quotation Quote(string id, int version) => new()
    {
        Id = id,
        TenderInvitationId = "tin_1",
        ProjectId = "prj_1",
        OrgId = "org_a",
        SubmittedByUserId = "usr_pm",
        QuotationRefNo = "qref_" + version,
        TotalBidMinorUnits = 0,
        ProposedDurationMonths = 3,
        PaymentTermsText = "Milestone",
        Status = QuotationStatuses.Submitted,
        CreatedAt = Now,
        UpdatedAt = Now,
        VersionNo = version,
        ProposedStartDate = new DateOnly(2026, 12, 1),
        EstimatedCompletionDate = new DateOnly(2027, 3, 1),
        SubmittedAt = Now
    };
}
