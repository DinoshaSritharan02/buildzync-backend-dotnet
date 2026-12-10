using BuildZync.Application.Features.AgreementLifecycle;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.AgreementLifecycle;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Tests;

public sealed class AgreementLifecycleServiceTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T08:00:00Z");

    [Fact]
    public void Eligible_activation_is_not_persisted_while_policy_and_outbox_are_closed()
    {
        var quote = Quote();
        var project = new Project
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
        var invitation = new TenderInvitation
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
        var selected = QuotationSelectionRules.Select(
            new InvitationActor("usr_owner", AccountCategories.ProjectOwner, true),
            project,
            invitation,
            quote,
            [quote],
            null,
            "rnd_1",
            "qte_v1",
            1,
            1,
            null,
            Now).Value!;
        var draft = AgreementConfirmationRules.Draft(selected, "agr_1", 2500).Value!;
        var owner = AgreementConfirmationRules.Confirm(
            new InvitationActor("usr_owner", AccountCategories.ProjectOwner, true),
            draft, 1, draft.Fingerprint, 1, [], null, Now).Value!;
        var both = AgreementConfirmationRules.Confirm(
            new InvitationActor("usr_pm", AccountCategories.ContractorPm, true),
            owner,
            1,
            draft.Fingerprint,
            owner.RowVersion,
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
            ],
            null,
            Now).Value!;

        var blocked = new AgreementLifecycleService().DecideActivation(project, both, quote, Now);

        Assert.Equal(AgreementLifecycleFailures.ActivationBlocked, blocked.Failure);
        Assert.Null(blocked.Value);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, project.Status);
        Assert.False(AgreementLifecyclePolicy.ActivationReleaseApproved);
        Assert.False(AgreementLifecyclePolicy.OutboxPersistenceApproved);
    }

    private static Quotation Quote() => new()
    {
        Id = "qte_v1",
        TenderInvitationId = "tin_1",
        ProjectId = "prj_1",
        OrgId = "org_a",
        SubmittedByUserId = "usr_pm",
        QuotationRefNo = "qref_1",
        TotalBidMinorUnits = 0,
        ProposedDurationMonths = 3,
        PaymentTermsText = "Milestone",
        Status = QuotationStatuses.Submitted,
        CreatedAt = Now,
        UpdatedAt = Now,
        VersionNo = 1,
        ProposedStartDate = new DateOnly(2026, 12, 1),
        EstimatedCompletionDate = new DateOnly(2027, 3, 1),
        SubmittedAt = Now
    };
}
