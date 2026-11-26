using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Tests;

public class PrivateInvitationApplicationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Direct_issue_keeps_the_canonical_project_and_does_not_submit_a_quotation()
    {
        var store = new MemoryStore { Project = Draft(), Firms = [Firm("org_a", "Verified")] };
        var service = Service(store, new SequenceIds());

        var issued = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_a"]), CancellationToken.None);

        Assert.True(issued.Succeeded);
        var invitation = Assert.Single(issued.Invitations!);
        Assert.Equal("prj_owned", invitation.ProjectId);
        Assert.Equal(InvitationStatuses.Invited, invitation.Status);
        Assert.Null(invitation.AcceptedAt);
        Assert.Null(invitation.SubmittedQuotationId);
        Assert.Equal(1, store.InsertCount);
        Assert.Equal(0, store.ProjectWrites);
        Assert.Equal("Draft", store.Project.Status);
    }

    [Fact]
    public async Task Competitive_issue_accepts_three_distinct_verified_firms()
    {
        var store = new MemoryStore
        {
            Project = Draft(),
            Firms = [Firm("org_a", "Verified"), Firm("org_b", "Verified"), Firm("org_c", "Verified")]
        };
        var service = Service(store, new SequenceIds());

        var issued = await service.IssueAsync(
            Owner(),
            Input(InvitationKinds.Competitive, ["org_a", "org_b", "org_c"]),
            CancellationToken.None);

        Assert.Equal(3, issued.Invitations!.Count);
        Assert.Equal(1, store.InsertCount);
    }

    [Fact]
    public async Task Duplicate_and_ineligible_firms_do_not_insert()
    {
        var store = new MemoryStore
        {
            Project = Draft(),
            Firms = [Firm("org_a", "Verified"), Firm("org_b", "PendingReview")],
            Invitations = [Invitation("prj_owned", "org_a")]
        };
        var service = Service(store, new ThrowingIds());

        var duplicate = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_a"]), CancellationToken.None);
        var ineligible = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_b"]), CancellationToken.None);
        var missing = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_missing"]), CancellationToken.None);

        Assert.Equal(InvitationFailures.DuplicateFirm, duplicate.Failure);
        Assert.Equal(InvitationFailures.FirmIneligible, ineligible.Failure);
        Assert.Equal(InvitationFailures.FirmNotFound, missing.Failure);
        Assert.Equal(0, store.InsertCount);
        Assert.Null(duplicate.Invitations);
    }

    [Fact]
    public async Task An_id_collision_does_not_return_stored_invitations()
    {
        var store = new MemoryStore { Project = Draft(), Firms = [Firm("org_a", "Verified")], InsertResult = false };
        var service = Service(store, new SequenceIds());

        var issued = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_a"]), CancellationToken.None);

        Assert.Equal(InvitationFailures.IdConflict, issued.Failure);
        Assert.Null(issued.Round);
        Assert.Null(issued.Invitations);
    }

    [Fact]
    public async Task Cross_owner_unauthenticated_wrong_role_and_non_draft_are_denied()
    {
        var store = new MemoryStore { Project = Draft(), Firms = [Firm("org_a", "Verified")] };
        var service = Service(store, new ThrowingIds());
        var input = Input(InvitationKinds.DirectQuotation, ["org_a"]);

        var foreign = await service.IssueAsync(Owner("usr_other"), input, CancellationToken.None);
        var anonymous = await service.IssueAsync(null, input, CancellationToken.None);
        var contractor = await service.IssueAsync(Pm(), input, CancellationToken.None);
        store.Project.Status = "Active";
        var active = await service.IssueAsync(Owner(), input, CancellationToken.None);

        Assert.Equal(InvitationFailures.NotOwner, foreign.Failure);
        Assert.Equal(InvitationFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(InvitationFailures.WrongRole, contractor.Failure);
        Assert.Equal(InvitationFailures.NotDraft, active.Failure);
        Assert.Null(foreign.Invitations);
        Assert.DoesNotContain("Secret title", foreign.Message, StringComparison.Ordinal);
        Assert.Equal(0, store.InsertCount);
    }

    [Fact]
    public async Task Client_supplied_owner_identity_is_rejected()
    {
        var store = new MemoryStore { Project = Draft(), Firms = [Firm("org_a", "Verified")] };
        var service = Service(store, new ThrowingIds());
        var input = Input(InvitationKinds.DirectQuotation, ["org_a"]) with { ClientSuppliedOwnerUserId = "usr_owner_a" };

        var issued = await service.IssueAsync(Owner(), input, CancellationToken.None);

        Assert.Equal(InvitationFailures.ClientOwnerRejected, issued.Failure);
        Assert.Equal(0, store.InsertCount);
    }

    [Fact]
    public async Task A_contractor_cannot_read_another_firms_invitation()
    {
        var own = Invitation("prj_owned", "org_a");
        var other = Invitation("prj_owned", "org_b");
        other.Id = "tin_secret";
        var store = new MemoryStore
        {
            Invitations = [own, other],
            Memberships = [Membership("usr_pm", "org_a")]
        };
        var service = Service(store, new SequenceIds());

        var list = await service.ListOwnAsync(Pm(), CancellationToken.None);
        var denied = await service.ReadOwnAsync(Pm(), "tin_secret", CancellationToken.None);

        Assert.Equal(["org_a"], list.Invitations!.Select(invitation => invitation.OrgId).ToArray());
        Assert.Equal(InvitationFailures.NotFound, denied.Failure);
        Assert.Null(denied.Invitations);
        Assert.DoesNotContain("tin_secret", denied.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("org_b", denied.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Directory_search_omits_unverified_firms()
    {
        var store = new MemoryStore
        {
            Firms = [Firm("org_a", "Verified"), Firm("org_b", "PendingReview")]
        };
        var service = Service(store, new SequenceIds());

        var found = await service.SearchDirectoryAsync(new ContractorDirectoryFilter(null, null, null), CancellationToken.None);

        Assert.Equal("org_a", Assert.Single(found.Directory!).OrganisationId);
    }

    [Fact]
    public async Task Eligibility_uses_the_server_clock_and_a_race_cannot_insert_a_second_firm_row()
    {
        var expired = Firm("org_old", "Verified");
        expired.VerificationExpiresAt = new DateOnly(2026, 11, 24);
        var store = new MemoryStore { Project = Draft(), Firms = [Firm("org_a", "Verified"), expired] };
        var service = Service(store, new SequenceIds());

        var directory = await service.SearchDirectoryAsync(new ContractorDirectoryFilter(null, null, null), CancellationToken.None);
        var rejected = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_old"]), CancellationToken.None);
        store.BeforeInsert = () => store.Invitations.Add(Invitation("prj_owned", "org_a"));
        var raced = await service.IssueAsync(Owner(), Input(InvitationKinds.DirectQuotation, ["org_a"]), CancellationToken.None);

        Assert.Equal(["org_a"], directory.Directory!.Select(card => card.OrganisationId).ToArray());
        Assert.Equal(InvitationFailures.FirmIneligible, rejected.Failure);
        Assert.Equal(InvitationFailures.DuplicateFirm, raced.Failure);
        Assert.Null(raced.Invitations);
        Assert.DoesNotContain("Secret title", raced.Message, StringComparison.Ordinal);
        Assert.Single(store.Invitations);
        Assert.Equal(InvitationStatuses.Invited, store.Invitations[0].Status);
    }

    [Fact]
    public async Task The_invited_pm_can_accept_without_a_quotation_award_or_activation()
    {
        var invitation = Invitation("prj_owned", "org_a");
        var rival = Invitation("prj_owned", "org_b");
        var store = new MemoryStore
        {
            Project = Draft(),
            Invitations = [invitation, rival],
            Memberships = [Membership("usr_pm", "org_a")]
        };
        var service = Service(store, new SequenceIds());

        var accepted = await service.RespondAsync(
            Pm(),
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null),
            CancellationToken.None);

        var acceptedInvitation = Assert.Single(accepted.Invitations!);
        Assert.Equal("Accepted", acceptedInvitation.Status);
        Assert.Equal(Now, acceptedInvitation.AcceptedAt);
        Assert.Null(acceptedInvitation.SubmittedQuotationId);
        Assert.Equal("prj_owned", acceptedInvitation.ProjectId);
        Assert.Equal(invitation.TenderRoundId, acceptedInvitation.TenderRoundId);
        Assert.Equal(InvitationStatuses.Invited, rival.Status);
        Assert.Equal("Draft", store.Project!.Status);
        Assert.Null(store.Project.AwardedContractorOrgId);
        Assert.Equal(0, store.ProjectWrites);
    }

    [Fact]
    public async Task A_second_response_and_a_concurrent_response_do_not_overwrite_the_committed_row()
    {
        var invitation = Invitation("prj_owned", "org_a");
        var store = new MemoryStore
        {
            Project = Draft(),
            Invitations = [invitation],
            Memberships = [Membership("usr_pm", "org_a")]
        };
        var service = Service(store, new SequenceIds());
        var accept = new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null);
        await service.RespondAsync(Pm(), accept, CancellationToken.None);
        var repeated = await service.RespondAsync(Pm(), accept, CancellationToken.None);

        invitation.Status = InvitationStatuses.Invited;
        invitation.AcceptedAt = null;
        invitation.DeclinedReason = null;
        store.BeforeResponse = () =>
        {
            invitation.Status = "Declined";
            invitation.DeclinedReason = "Already answered";
        };
        var raced = await service.RespondAsync(Pm(), accept, CancellationToken.None);

        Assert.Equal(InvitationFailures.InvalidTransition, repeated.Failure);
        Assert.Null(repeated.Invitations);
        Assert.Equal(InvitationFailures.StaleResponse, raced.Failure);
        Assert.Null(raced.Invitations);
        Assert.Equal("Declined", invitation.Status);
        Assert.Null(invitation.AcceptedAt);
        Assert.Null(invitation.SubmittedQuotationId);
    }

    [Fact]
    public async Task Wrong_pm_inactive_membership_and_client_organisation_cannot_respond_or_read_a_file()
    {
        var invitation = Invitation("prj_owned", "org_a");
        invitation.TenderTitle = "Secret title";
        var store = new MemoryStore
        {
            Invitations = [invitation],
            Memberships =
            [
                Membership("usr_other", "org_b"),
                new OrganisationMembership
                {
                    Id = "mem_suspended",
                    OrgId = "org_a",
                    UserId = "usr_suspended",
                    MembershipRole = "ContractorPM",
                    Status = "Suspended",
                    CreatedAt = Now
                }
            ],
            Documents =
            [
                new TenderInvitationDocument
                {
                    Id = "doc_secret",
                    TenderInvitationId = invitation.Id,
                    ProjectAttachmentId = "att_secret",
                    SharedAt = Now,
                    CreatedByUserId = "usr_owner_a"
                }
            ]
        };
        var service = Service(store, new SequenceIds());
        var input = new InvitationResponseInput(invitation.Id, InvitationDecisions.Decline, "Not taking this tender", null);

        var other = await service.RespondAsync(Pm("usr_other"), input, CancellationToken.None);
        var suspended = await service.RespondAsync(Pm("usr_suspended"), input, CancellationToken.None);
        var anonymous = await service.RespondAsync(null, input, CancellationToken.None);
        var owner = await service.RespondAsync(Owner(), input, CancellationToken.None);
        var missing = await service.RespondAsync(Pm(), new InvitationResponseInput("tin_missing", InvitationDecisions.Accept, null, null), CancellationToken.None);
        var clientOrg = await service.RespondAsync(
            Pm(),
            input with { ClientSuppliedOrganisationId = "org_a" },
            CancellationToken.None);
        var file = await service.ReadSharedDocumentAsync(Pm("usr_other"), invitation.Id, "doc_secret", CancellationToken.None);

        Assert.Equal(InvitationFailures.NotFound, other.Failure);
        Assert.Equal(InvitationFailures.NotFound, suspended.Failure);
        Assert.Equal(InvitationFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(InvitationFailures.WrongRole, owner.Failure);
        Assert.Equal(InvitationFailures.NotFound, missing.Failure);
        Assert.Equal(InvitationFailures.ClientOrganisationRejected, clientOrg.Failure);
        Assert.Equal(InvitationFailures.NotFound, file.Failure);
        Assert.Null(file.Document);
        Assert.DoesNotContain("att_secret", file.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret title", other.Message, StringComparison.Ordinal);
        Assert.Equal(InvitationStatuses.Invited, invitation.Status);
        Assert.Equal(0, store.ResponseCount);
    }

    private static PrivateInvitationApplicationService Service(MemoryStore store, IPrivateInvitationIdGenerator ids) =>
        new(store, ids, new FixedClock(Now));

    private static ActorContext Owner(string userId = "usr_owner_a") => new() { UserId = userId, Role = ActorRole.Owner };

    private static ActorContext Pm(string userId = "usr_pm") => new() { UserId = userId, Role = ActorRole.ContractorPm, OrganisationId = "org_client" };

    private static InvitationIssueInput Input(string kind, IReadOnlyList<string> orgIds) =>
        new("prj_owned", kind, orgIds, new DateOnly(2026, 12, 15), null, null);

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

    private static Organisation Firm(string id, string state) => new()
    {
        Id = id,
        OwnerPmUserId = "usr_hidden",
        LegalName = "Legal",
        TradingName = "Trade",
        BusinessRegNo = "PV",
        CidaGrade = "CIDA C1",
        LocationSummary = "Colombo",
        HeadOfficeAddress = "Hidden",
        ServiceCategories = ["Residential"],
        ServiceDistricts = ["Colombo"],
        VerificationState = state,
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
        TenderRoundId = "rnd_existing"
    };

    private static OrganisationMembership Membership(string userId, string orgId) => new()
    {
        Id = "mem_" + orgId,
        OrgId = orgId,
        UserId = userId,
        MembershipRole = "ContractorPM",
        Status = "Active",
        CreatedAt = Now
    };

    private sealed class MemoryStore : IPrivateInvitationStore
    {
        public Project? Project { get; set; }

        public List<Organisation> Firms { get; set; } = [];

        public List<TenderInvitation> Invitations { get; set; } = [];

        public List<OrganisationMembership> Memberships { get; set; } = [];

        public bool InsertResult { get; set; } = true;

        public Action? BeforeInsert { get; set; }

        public Action? BeforeResponse { get; set; }

        public List<TenderInvitationDocument> Documents { get; set; } = [];

        public int InsertCount { get; private set; }

        public int ResponseCount { get; private set; }

        public int ProjectWrites { get; private set; }

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(Project?.Id == projectId ? Project : null);

        public Task<IReadOnlyList<Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(Firms.Where(firm => firm.VerificationState == "Verified").ToArray());

        public Task<IReadOnlyList<Organisation>> FindOrganisationsAsync(
            IReadOnlyCollection<string> organisationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(Firms.Where(firm => organisationIds.Contains(firm.Id)).ToArray());

        public Task<IReadOnlyList<TenderInvitation>> ListProjectInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>(Invitations.Where(invitation => invitation.ProjectId == projectId).ToArray());

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult(Invitations.FirstOrDefault(invitation => invitation.Id == invitationId));

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsForOrganisationsAsync(
            IReadOnlyCollection<string> organisationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>(Invitations.Where(invitation => organisationIds.Contains(invitation.OrgId)).ToArray());

        public Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OrganisationMembership>>(Memberships.Where(membership => membership.UserId == userId).ToArray());

        public Task<TenderInvitationDocument?> FindDocumentAsync(string documentId, CancellationToken cancellationToken) =>
            Task.FromResult(Documents.FirstOrDefault(document => document.Id == documentId));

        public Task<InvitationPersistenceResult> InsertRoundAsync(
            TenderRound round,
            IReadOnlyList<TenderInvitation> invitations,
            CancellationToken cancellationToken)
        {
            InsertCount++;
            BeforeInsert?.Invoke();
            BeforeInsert = null;
            if (!InsertResult)
            {
                return Task.FromResult(InvitationPersistenceResult.NotStored);
            }

            if (invitations.Any(invitation => Invitations.Any(existing =>
                    existing.ProjectId == invitation.ProjectId && existing.OrgId == invitation.OrgId)))
            {
                return Task.FromResult(InvitationPersistenceResult.DuplicateFirm);
            }

            Invitations.AddRange(invitations);
            return Task.FromResult(InvitationPersistenceResult.Stored);
        }

        public Task<bool> CommitResponseAsync(
            TenderInvitation updated,
            string expectedStatus,
            CancellationToken cancellationToken)
        {
            BeforeResponse?.Invoke();
            BeforeResponse = null;
            var current = Invitations.FirstOrDefault(invitation => invitation.Id == updated.Id);
            if (current is null
                || current.Status != expectedStatus
                || current.SubmittedQuotationId is not null
                || current.ProjectId != updated.ProjectId
                || current.TenderRoundId != updated.TenderRoundId
                || current.OrgId != updated.OrgId)
            {
                return Task.FromResult(false);
            }

            current.Status = updated.Status;
            current.AcceptedAt = updated.AcceptedAt;
            current.DeclinedReason = updated.DeclinedReason;
            current.UpdatedAt = updated.UpdatedAt;
            ResponseCount++;
            return Task.FromResult(true);
        }
    }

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

    private sealed class FixedClock(DateTimeOffset now) : IInvitationClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
