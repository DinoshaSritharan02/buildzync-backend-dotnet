using System.Text.Json;
using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Tests;

public sealed class M2ApprovedOperationTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T08:00:00Z");

    [Fact]
    public async Task Create_returns_201_and_persists_budget_months_and_start_date()
    {
        var operations = Operations();
        var owner = Owner("usr_owner");
        var created = await operations.CreateProjectAsync(owner, ValidDraft(), "trace-create", CancellationToken.None);
        var detail = Assert.IsType<OwnerProjectDetail>(created.Body);
        Assert.Equal(TenderHandlerResult.Created, created.StatusCode);
        Assert.Equal(detail.ETag, created.ETag);
        Assert.Equal(OwnerDraftRules.PhysicalDurationDefault, detail.RequestedHandoverMonths);
        Assert.Null(detail.BaselineBudgetMinorUnits);
        Assert.StartsWith("prj_", detail.ProjectId, StringComparison.Ordinal);

        var rich = await operations.CreateProjectAsync(owner, new OwnerProjectWriteRequest
        {
            Title = "House",
            District = "Colombo",
            Location = "Borella",
            ProjectType = "Residential",
            ScopeDescription = "Replace the roof",
            EstimatedAreaSqFt = 2500,
            FinishTier = "Semi-Luxury",
            BudgetMinorUnits = "1850000000",
            RequestedHandoverMonths = 18,
            TargetStartDate = "2027-02-01",
            CoverPhotoAsset = "assets/hero.png",
            Attachments = ["plan.pdf"]
        }, "trace-fields", CancellationToken.None);
        var richDetail = Assert.IsType<OwnerProjectDetail>(rich.Body);
        Assert.Equal(TenderHandlerResult.Created, rich.StatusCode);
        Assert.Equal("1850000000", richDetail.BaselineBudgetMinorUnits);
        Assert.Equal(18, richDetail.RequestedHandoverMonths);
        Assert.Equal("2027-02-01", richDetail.OwnerRequiredStartDate);

        var invalidBudget = await operations.CreateProjectAsync(owner, new OwnerProjectWriteRequest
        {
            Title = "House",
            District = "Colombo",
            Location = "Borella",
            ProjectType = "Residential",
            BudgetMinorUnits = "-5"
        }, "trace-bad-budget", CancellationToken.None);
        var problem = Assert.IsType<ApiProblem>(invalidBudget.Body);
        Assert.Equal(400, problem.Status);
        Assert.Equal("invalid-metadata", problem.Code);
        Assert.DoesNotContain("errorCode", JsonSerializer.Serialize(problem, Json), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_denies_a_foreign_owner_and_edit_enforces_if_match()
    {
        var drafts = new DraftMemory();
        var operations = Operations(drafts);
        var owner = Owner("usr_owner");
        var created = await operations.CreateProjectAsync(owner, ValidDraft(), "trace", CancellationToken.None);
        var detail = Assert.IsType<OwnerProjectDetail>(created.Body);

        var foreign = await operations.ReadProjectAsync(Owner("usr_other"), detail.ProjectId, "trace", CancellationToken.None);
        var hidden = Assert.IsType<ApiProblem>(foreign.Body);
        Assert.Equal(404, hidden.Status);
        Assert.Equal("not-found", hidden.Code);

        var missing = await operations.EditProjectAsync(owner, detail.ProjectId, ValidDraft(), null, "trace", CancellationToken.None);
        Assert.Equal("precondition-required", Assert.IsType<ApiProblem>(missing.Body).Code);
        var malformed = await operations.EditProjectAsync(owner, detail.ProjectId, ValidDraft(), "2", "trace", CancellationToken.None);
        Assert.Equal(400, malformed.StatusCode);
        Assert.Equal("precondition-malformed", Assert.IsType<ApiProblem>(malformed.Body).Code);

        var stale = await operations.EditProjectAsync(owner, detail.ProjectId, EditedDraft(), "\"99\"", "trace", CancellationToken.None);
        Assert.Equal(412, stale.StatusCode);
        Assert.Equal("stale-version", Assert.IsType<ApiProblem>(stale.Body).Code);

        var edited = await operations.EditProjectAsync(owner, detail.ProjectId, EditedDraft(), detail.ETag, "trace", CancellationToken.None);
        Assert.Equal(TenderHandlerResult.Ok, edited.StatusCode);
        Assert.Equal("Edited", Assert.IsType<OwnerProjectDetail>(edited.Body).Title);
        Assert.Equal(edited.ETag, Assert.IsType<OwnerProjectDetail>(edited.Body).ETag);
    }

    [Fact]
    public async Task Directory_returns_only_the_public_card_and_rejects_unsupported_search()
    {
        var invitations = new InvitationMemory
        {
            Organisations =
            [
                new Organisation
                {
                    Id = "org_a",
                    OwnerPmUserId = "usr_secret_pm",
                    LegalName = "Secret Legal Name",
                    TradingName = "Firm A",
                    BusinessRegNo = "BR-SECRET",
                    CidaGrade = "C3",
                    LocationSummary = "Colombo",
                    HeadOfficeAddress = "Secret Head Office",
                    ServiceCategories = ["Residential"],
                    ServiceDistricts = ["Colombo"],
                    VerificationState = ContractorVerificationStates.Verified,
                    FeaturedOnLanding = true,
                    CreatedAt = Now
                },
                new Organisation
                {
                    Id = "org_unfeatured",
                    OwnerPmUserId = "usr_pm_unfeatured",
                    LegalName = "Unfeatured Firm",
                    TradingName = "Firm B Unfeatured",
                    BusinessRegNo = "BR-2",
                    CidaGrade = "C3",
                    LocationSummary = "Colombo",
                    HeadOfficeAddress = "Hidden Office",
                    ServiceCategories = ["Residential"],
                    ServiceDistricts = ["Colombo"],
                    VerificationState = ContractorVerificationStates.Verified,
                    FeaturedOnLanding = false,
                    CreatedAt = Now
                }
            ]
        };
        var operations = Operations(invitations: invitations);
        var found = await operations.SearchDirectoryAsync(
            new Dictionary<string, string?> { ["district"] = "Colombo", ["cidaGrade"] = "C3" },
            "trace",
            CancellationToken.None);
        var directory = Assert.IsType<ContractorDirectoryResponse>(found.Body);
        Assert.Equal(TenderHandlerResult.Ok, found.StatusCode);
        Assert.False(directory.PageApplied);
        Assert.Equal(2, directory.Items.Count);
        Assert.All(directory.Items, item => Assert.Equal("Verified", item.VerificationState));

        var featuredFound = await operations.SearchDirectoryAsync(
            new Dictionary<string, string?> { ["district"] = "Colombo", ["featuredOnly"] = "true" },
            "trace",
            CancellationToken.None);
        var featuredDir = Assert.IsType<ContractorDirectoryResponse>(featuredFound.Body);
        Assert.Single(featuredDir.Items);
        Assert.Equal("org_a", featuredDir.Items[0].OrganisationId);
        Assert.True(featuredDir.Items[0].IsFeaturedOnLanding);
        var json = JsonSerializer.Serialize(directory, Json);
        Assert.Contains("Firm A", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret Legal Name", json, StringComparison.Ordinal);
        Assert.DoesNotContain("BR-SECRET", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret Head Office", json, StringComparison.Ordinal);
        Assert.DoesNotContain("usr_secret_pm", json, StringComparison.Ordinal);

        var rejected = await operations.SearchDirectoryAsync(
            new Dictionary<string, string?> { ["q"] = "villa", ["savedOnly"] = "true" },
            "trace",
            CancellationToken.None);
        Assert.Equal("search-unsupported", Assert.IsType<ApiProblem>(rejected.Body).Code);
    }

    [Fact]
    public async Task Comparison_uses_the_round_id_and_keeps_null_distinct_from_zero()
    {
        var comparison = new ComparisonMemory();
        var operations = Operations(comparison: comparison);
        var result = await operations.CompareBidsAsync(Owner("usr_owner"), "prj_1", "rnd_1", "trace", CancellationToken.None);
        var body = Assert.IsType<BidsComparisonResponse>(result.Body);
        Assert.Equal(TenderHandlerResult.Ok, result.StatusCode);
        Assert.Equal("rnd_1", body.TenderRoundId);
        var bid = Assert.Single(body.Bids);
        Assert.Equal("tin_1", bid.InvitationId);
        Assert.Equal("rnd_1", bid.TenderRoundId);
        Assert.True(bid.SelectionReady);
        Assert.Equal("0", bid.TotalBidMinorUnits);
        Assert.Null(Assert.Single(bid.Lines).AmountMinorUnits);

        var otherRound = await operations.CompareBidsAsync(Owner("usr_owner"), "prj_1", "rnd_other", "trace", CancellationToken.None);
        Assert.Empty(Assert.IsType<BidsComparisonResponse>(otherRound.Body).Bids);
        var foreign = await operations.CompareBidsAsync(Owner("usr_other"), "prj_1", "rnd_1", "trace", CancellationToken.None);
        Assert.Equal(404, foreign.StatusCode);
    }

    [Fact]
    public async Task Accept_and_decline_use_the_invitation_id_and_deny_the_wrong_membership()
    {
        var invitations = new InvitationMemory();
        var operations = Operations(invitations: invitations);
        var stranger = Contractor("usr_stranger");
        var denied = await operations.AcceptInvitationAsync(stranger, "tin_1", null, "trace", CancellationToken.None);
        Assert.Equal(404, denied.StatusCode);
        Assert.Equal("not-found", Assert.IsType<ApiProblem>(denied.Body).Code);

        var member = Contractor("usr_pm");
        var bodied = await operations.AcceptInvitationAsync(member, "tin_1", new TenderAcceptRequest(), "trace", CancellationToken.None);
        Assert.Equal(400, bodied.StatusCode);
        Assert.Equal("invalid-metadata", Assert.IsType<ApiProblem>(bodied.Body).Code);
        Assert.Equal(InvitationStatuses.Invited, invitations.Invitation.Status);

        var forgedOrganisation = await operations.AcceptInvitationAsync(
            member,
            "tin_1",
            new TenderAcceptRequest { OrganisationId = "org_forged" },
            "trace",
            CancellationToken.None);
        Assert.Equal(400, forgedOrganisation.StatusCode);
        Assert.Equal("invalid-metadata", Assert.IsType<ApiProblem>(forgedOrganisation.Body).Code);
        Assert.Equal(InvitationStatuses.Invited, invitations.Invitation.Status);

        var accepted = await operations.AcceptInvitationAsync(member, "tin_1", null, "trace", CancellationToken.None);
        var receipt = Assert.IsType<TenderInvitationItem>(accepted.Body);
        Assert.Equal(TenderHandlerResult.Ok, accepted.StatusCode);
        Assert.Equal("tin_1", receipt.InvitationId);
        Assert.Equal("rnd_1", receipt.TenderRoundId);

        invitations.Invitation.Status = InvitationStatuses.Invited;
        invitations.Invitation.AcceptedAt = null;
        var declined = await operations.DeclineInvitationAsync(
            member,
            "tin_1",
            new TenderDeclineRequest { Explanation = "Capacity is full" },
            "trace",
            CancellationToken.None);
        var declinedItem = Assert.IsType<TenderInvitationItem>(declined.Body);
        Assert.Equal(TenderHandlerResult.Ok, declined.StatusCode);
        Assert.Equal("tin_1", declinedItem.InvitationId);
        Assert.Equal("Capacity is full", declinedItem.Explanation);

        invitations.Invitation.Status = InvitationStatuses.Invited;
        invitations.Invitation.AcceptedAt = null;
        var coded = await operations.DeclineInvitationAsync(
            member,
            "tin_1",
            new TenderDeclineRequest { Explanation = "Capacity is full", ReasonCode = "BUSY" },
            "trace",
            CancellationToken.None);
        Assert.Equal(TenderHandlerResult.Ok, coded.StatusCode);
        var codedItem = Assert.IsType<TenderInvitationItem>(coded.Body);
        Assert.Contains("BUSY", codedItem.Explanation, StringComparison.Ordinal);
    }

    private static ApprovedTenderOperations Operations(
        DraftMemory? drafts = null,
        InvitationMemory? invitations = null,
        ComparisonMemory? comparison = null) =>
        new(
            new OwnerDraftApplicationService(drafts ?? new DraftMemory(), new GuidDraftIdGenerator()),
            new PrivateInvitationApplicationService(
                invitations ?? new InvitationMemory(),
                new GuidPrivateInvitationIdGenerator(),
                new FixedClock()),
            new OwnerQuoteComparisonService(comparison ?? new ComparisonMemory()));

    private static ActorContext Owner(string userId) => new()
    {
        UserId = userId,
        Role = ActorRole.Owner,
        OrganisationId = null
    };

    private static ActorContext Contractor(string userId) => new()
    {
        UserId = userId,
        Role = ActorRole.ContractorPm,
        OrganisationId = null
    };

    private static OwnerProjectWriteRequest ValidDraft() => new()
    {
        Title = "House",
        District = "Colombo",
        Location = "Borella",
        ProjectType = "Residential"
    };

    private static OwnerProjectWriteRequest EditedDraft() => new()
    {
        Title = "Edited",
        District = "Colombo",
        Location = "Borella",
        ProjectType = "Residential"
    };

    private sealed class FixedClock : IInvitationClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class DraftMemory : IOwnerDraftStore
    {
        private readonly Dictionary<string, Project> projects = new(StringComparer.Ordinal);

        public Task<Project?> FindAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(projects.TryGetValue(projectId, out var project) ? project : null);

        public Task<bool> InsertIfAbsentAsync(Project project, CancellationToken cancellationToken)
        {
            if (projects.ContainsKey(project.Id))
            {
                return Task.FromResult(false);
            }

            projects[project.Id] = project;
            return Task.FromResult(true);
        }

        public Task UpdateAsync(Project project, long originalRowVersion, CancellationToken cancellationToken)
        {
            if (!projects.TryGetValue(project.Id, out var stored) || stored.RowVersion != originalRowVersion)
            {
                throw new OwnerDraftConcurrencyConflictException();
            }

            projects[project.Id] = project;
            return Task.CompletedTask;
        }
    }

    private sealed class InvitationMemory : IPrivateInvitationStore
    {
        public List<Organisation> Organisations { get; init; } = [];

        public TenderInvitation Invitation { get; } = new()
        {
            Id = "tin_1",
            ProjectId = "prj_1",
            OrgId = "org_a",
            InvitedByUserId = "usr_owner",
            TenderTitle = "House",
            TenderRefNo = "tnd_1",
            Status = InvitationStatuses.Invited,
            SubmissionDeadline = new DateOnly(2026, 12, 15),
            CreatedAt = Now,
            UpdatedAt = Now,
            TenderRoundId = "rnd_1"
        };

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<Project?>(null);

        public Task<IReadOnlyList<Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(Organisations);

        public Task<IReadOnlyList<Organisation>> FindOrganisationsAsync(
            IReadOnlyCollection<string> organisationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>([]);

        public Task<IReadOnlyList<TenderInvitation>> ListProjectInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>([]);

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(invitationId, Invitation.Id, StringComparison.Ordinal) ? Invitation : null);

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsForOrganisationsAsync(
            IReadOnlyCollection<string> organisationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>([]);

        public Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken)
        {
            IReadOnlyList<OrganisationMembership> memberships = string.Equals(userId, "usr_pm", StringComparison.Ordinal)
                ?
                [
                    new OrganisationMembership
                    {
                        Id = "mem_1",
                        OrgId = "org_a",
                        UserId = userId,
                        MembershipRole = AccountCategories.ContractorPm,
                        Status = "Active",
                        CreatedAt = Now
                    }
                ]
                : [];
            return Task.FromResult(memberships);
        }

        public Task<InvitationPersistenceResult> InsertRoundAsync(
            TenderRound round,
            IReadOnlyList<TenderInvitation> invitations,
            CancellationToken cancellationToken) =>
            Task.FromResult(InvitationPersistenceResult.NotStored);

        public Task<TenderInvitationDocument?> FindDocumentAsync(string documentId, CancellationToken cancellationToken) =>
            Task.FromResult<TenderInvitationDocument?>(null);

        public Task<bool> CommitResponseAsync(TenderInvitation updated, string expectedStatus, CancellationToken cancellationToken)
        {
            if (!string.Equals(Invitation.Status, expectedStatus, StringComparison.Ordinal))
            {
                return Task.FromResult(false);
            }

            Invitation.Status = updated.Status;
            Invitation.AcceptedAt = updated.AcceptedAt;
            Invitation.DeclinedReason = updated.DeclinedReason;
            Invitation.UpdatedAt = updated.UpdatedAt;
            return Task.FromResult(true);
        }
    }

    private sealed class ComparisonMemory : IOwnerQuoteComparisonStore
    {
        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<Project?>(new Project
            {
                Id = "prj_1",
                OwnerUserId = "usr_owner",
                ProjectCode = new string('b', 32),
                Title = "House",
                District = "Colombo",
                Location = "Borella",
                ProjectType = "Residential",
                Status = "Draft",
                CreatedAt = Now,
                UpdatedAt = Now
            });

        public Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult<Quotation?>(null);

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult<TenderInvitation?>(null);

        public Task<TenderRound?> FindRoundAsync(string roundId, CancellationToken cancellationToken) =>
            Task.FromResult<TenderRound?>(null);

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>(
            [
                new TenderInvitation
                {
                    Id = "tin_1",
                    ProjectId = "prj_1",
                    OrgId = "org_a",
                    InvitedByUserId = "usr_owner",
                    TenderTitle = "House",
                    TenderRefNo = "tnd_1",
                    Status = InvitationStatuses.Invited,
                    SubmissionDeadline = new DateOnly(2026, 12, 15),
                    CreatedAt = Now,
                    UpdatedAt = Now,
                    TenderRoundId = "rnd_1"
                }
            ]);

        public Task<IReadOnlyList<Quotation>> ListQuotationsAsync(
            IReadOnlyCollection<string> invitationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Quotation>>(
            [
                new Quotation
                {
                    Id = "qte_1",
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
                    SubmittedAt = Now,
                    ProposedStartDate = new DateOnly(2026, 12, 1),
                    EstimatedCompletionDate = new DateOnly(2027, 3, 1)
                }
            ]);

        public Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(
            IReadOnlyCollection<string> quotationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QuotationLineItem>>(
            [
                new QuotationLineItem
                {
                    Id = "qli_1",
                    QuotationId = "qte_1",
                    ItemCode = "A",
                    Description = "Concrete",
                    Unit = "m3",
                    Quantity = 1m,
                    AmountMinorUnits = null
                }
            ]);

        public Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(
            IReadOnlyCollection<string> organisationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(
            [
                new Organisation
                {
                    Id = "org_a",
                    OwnerPmUserId = "usr_secret_pm",
                    LegalName = "Secret Legal Name",
                    TradingName = "Firm A",
                    BusinessRegNo = "BR-SECRET",
                    CidaGrade = "C3",
                    LocationSummary = "Colombo",
                    HeadOfficeAddress = "Secret Head Office",
                    ServiceCategories = ["Residential"],
                    ServiceDistricts = ["Colombo"],
                    VerificationState = ContractorVerificationStates.Verified,
                    CreatedAt = Now
                }
            ]);
    }
}
