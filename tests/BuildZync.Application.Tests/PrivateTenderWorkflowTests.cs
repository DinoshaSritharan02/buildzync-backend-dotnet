using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.Quotations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Tests;

/// <summary>
/// Application-boundary workflow. The ledger is in memory. It is not an HTTP call and it is not PostgreSQL.
/// </summary>
public class PrivateTenderWorkflowTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 8, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_direct_tender_keeps_the_submitted_version_until_the_next_submission()
    {
        var flow = Flow();
        var created = await flow.Drafts.CreateAsync(Owner(), Draft("House"), Now, CancellationToken.None);
        var project = created.Project!;
        var reopened = await flow.Drafts.ReadAsync(Owner(), project.Id, CancellationToken.None);
        var edited = await flow.Drafts.EditAsync(Owner(), project.Id, new DraftEditInput("House revised", null, null, null, null, null), 1, Now, CancellationToken.None);
        var directory = await flow.Invitations.SearchDirectoryAsync(new ContractorDirectoryFilter("Colombo", null, "Residential"), CancellationToken.None);
        var issued = await flow.Invitations.IssueAsync(Owner(), Issue(project.Id, InvitationKinds.DirectQuotation, ["org_a"], new DateOnly(2026, 12, 15)), CancellationToken.None);
        var own = await flow.Invitations.ListOwnAsync(Pm("usr_pm_a"), CancellationToken.None);
        var rival = await flow.Invitations.ListOwnAsync(Pm("usr_pm_b"), CancellationToken.None);
        var invitation = issued.Invitations!.Single();
        var accepted = await flow.Invitations.RespondAsync(Pm("usr_pm_a"), new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null), CancellationToken.None);
        var quoted = await flow.Quotations.CreateAsync(Pm("usr_pm_a"), Quote(invitation.Id, Line("Old concrete", null), Line("Priced zero", "0")), CancellationToken.None);
        var submitted = await flow.Quotations.SubmitAsync(Pm("usr_pm_a"), quoted.Quotation!.Id, 1, null, CancellationToken.None);
        var compared = await flow.Comparison.CompareAsync(Owner(), project.Id, null, CancellationToken.None);
        var revised = await flow.Quotations.ReviseAsync(Pm("usr_pm_a"), submitted.Quotation!.Id, null, CancellationToken.None);
        var duringDraft = await flow.Comparison.CompareAsync(Owner(), project.Id, null, CancellationToken.None);
        await flow.Quotations.ReplaceDraftAsync(Pm("usr_pm_a"), revised.Quotation!.Id, Quote(invitation.Id, Line("Revised concrete", "1800")), 1, CancellationToken.None);
        var second = await flow.Quotations.SubmitAsync(Pm("usr_pm_a"), revised.Quotation.Id, 2, null, CancellationToken.None);
        var latest = await flow.Comparison.CompareAsync(Owner(), project.Id, null, CancellationToken.None);

        Assert.StartsWith("prj_", project.Id, StringComparison.Ordinal);
        Assert.Equal(32, project.ProjectCode.Length);
        Assert.Equal("Draft", project.Status);
        Assert.Null(project.BaselineBudgetMinorUnits);
        Assert.Equal(OwnerDraftRules.PhysicalDurationDefault, project.RequestedHandoverMonths);
        Assert.Equal(project.Id, reopened.Project!.Id);
        Assert.Equal("House revised", edited.Project!.Title);
        Assert.Contains(directory.Directory!, card => card.OrganisationId == "org_a");
        Assert.Equal(InvitationKinds.DirectQuotation, issued.Round!.Kind);
        Assert.Equal("org_a", invitation.OrgId);
        Assert.Equal(invitation.Id, Assert.Single(own.Invitations!).Id);
        Assert.Empty(rival.Invitations!);
        Assert.Equal("Accepted", accepted.Invitations!.Single().Status);
        Assert.Null(flow.Ledger.Invitations.Single().SubmittedQuotationId);
        Assert.Equal(0, quoted.Lines!.Single(line => line.Description == "Priced zero").AmountMinorUnits);
        Assert.Null(quoted.Lines!.Single(line => line.Description == "Old concrete").AmountMinorUnits);
        Assert.Equal(QuotationStatuses.Submitted, submitted.Quotation!.Status);
        Assert.Equal("usr_pm_a", submitted.Quotation.SubmittedByUserId);
        var firstView = compared.Bids;
        var hiddenView = duringDraft.Bids;
        var latestView = latest.Bids;
        Assert.NotNull(firstView);
        Assert.NotNull(hiddenView);
        Assert.NotNull(latestView);
        var firstBid = Assert.Single(firstView);
        var hiddenBid = Assert.Single(hiddenView);
        var latestBid = Assert.Single(latestView);
        Assert.Equal(1, firstBid.VersionNo);
        Assert.Equal("Old concrete", firstBid.Lines.Single(line => line.AmountMinorUnits is null).Description);
        Assert.Equal(1, hiddenBid.VersionNo);
        Assert.DoesNotContain(hiddenBid.Lines, line => line.Description == "Revised concrete");
        Assert.Equal(2, latestBid.VersionNo);
        Assert.Equal("Revised concrete", Assert.Single(latestBid.Lines).Description);
        Assert.Equal(1800, latestBid.TotalBidMinorUnits);
        Assert.True(latestBid.SelectionReady);
        Assert.Equal("Draft", flow.Ledger.Projects.Single().Status);
        Assert.Equal(QuotationStatuses.Submitted, second.Quotation!.Status);
        Assert.Equal(QuotationStatuses.Submitted, flow.Ledger.Quotations.Single(quotation => quotation.Id == submitted.Quotation.Id).Status);
    }

    [Fact]
    public async Task A_competitive_tender_shows_only_the_firms_that_submitted()
    {
        var flow = Flow();
        var created = await flow.Drafts.CreateAsync(Owner(), Draft("Competitive house"), Now, CancellationToken.None);
        var projectId = created.Project!.Id;
        var issued = await flow.Invitations.IssueAsync(
            Owner(),
            Issue(projectId, InvitationKinds.Competitive, ["org_a", "org_b", "org_c"], new DateOnly(2026, 12, 15)),
            CancellationToken.None);
        var invitations = issued.Invitations!.OrderBy(invitation => invitation.OrgId, StringComparer.Ordinal).ToArray();
        await flow.Invitations.RespondAsync(Pm("usr_pm_a"), new InvitationResponseInput(invitations[0].Id, InvitationDecisions.Accept, null, null), CancellationToken.None);
        await flow.Invitations.RespondAsync(Pm("usr_pm_b"), new InvitationResponseInput(invitations[1].Id, InvitationDecisions.Accept, null, null), CancellationToken.None);
        var declined = await flow.Invitations.RespondAsync(
            Pm("usr_pm_c"),
            new InvitationResponseInput(invitations[2].Id, InvitationDecisions.Decline, "Capacity is full", null),
            CancellationToken.None);
        var first = await flow.Quotations.CreateAsync(Pm("usr_pm_a"), Quote(invitations[0].Id, Line("Firm A concrete", "2500")), CancellationToken.None);
        var second = await flow.Quotations.CreateAsync(Pm("usr_pm_b"), Quote(invitations[1].Id, Line("Firm B concrete", "2600")), CancellationToken.None);
        await flow.Quotations.SubmitAsync(Pm("usr_pm_a"), first.Quotation!.Id, 1, null, CancellationToken.None);
        await flow.Quotations.SubmitAsync(Pm("usr_pm_b"), second.Quotation!.Id, 1, null, CancellationToken.None);
        var compared = await flow.Comparison.CompareAsync(Owner(), projectId, null, CancellationToken.None);

        Assert.Equal(InvitationKinds.Competitive, issued.Round!.Kind);
        Assert.Equal(3, issued.Invitations!.Count);
        Assert.Equal("Declined", declined.Invitations!.Single().Status);
        var bids = compared.Bids;
        Assert.NotNull(bids);
        Assert.Equal(["org_a", "org_b", "org_c"], bids.Select(bid => bid.OrganisationId).ToArray());
        Assert.True(bids[0].SelectionReady);
        Assert.True(bids[1].SelectionReady);
        Assert.False(bids[2].SelectionReady);
        Assert.Equal(2500, bids[0].TotalBidMinorUnits);
        Assert.Equal(2600, bids[1].TotalBidMinorUnits);
        Assert.Null(bids[2].QuotationId);
        Assert.Empty(bids[2].Lines);
        Assert.Equal("Draft", flow.Ledger.Projects.Single().Status);
        Assert.Equal(2, flow.Ledger.Quotations.Count(quotation => quotation.Status == QuotationStatuses.Submitted));
    }

    [Fact]
    public async Task Retries_conflicts_and_foreign_actors_do_not_reveal_or_duplicate_the_tender()
    {
        var flow = Flow();
        var created = await flow.Drafts.CreateAsync(Owner(), Draft("House"), Now, CancellationToken.None);
        var again = await flow.Drafts.CreateAsync(Owner(), Draft("House"), Now, CancellationToken.None);
        var projectId = created.Project!.Id;
        var issued = await flow.Invitations.IssueAsync(Owner(), Issue(projectId, InvitationKinds.DirectQuotation, ["org_a"], new DateOnly(2026, 12, 15)), CancellationToken.None);
        var repeatedIssue = await flow.Invitations.IssueAsync(Owner(), Issue(projectId, InvitationKinds.DirectQuotation, ["org_a"], new DateOnly(2026, 12, 20)), CancellationToken.None);
        var invitation = issued.Invitations!.Single();
        await flow.Invitations.RespondAsync(Pm("usr_pm_a"), new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null), CancellationToken.None);
        var repeatedAccept = await flow.Invitations.RespondAsync(Pm("usr_pm_a"), new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null), CancellationToken.None);
        var quoted = await flow.Quotations.CreateAsync(Pm("usr_pm_a"), Quote(invitation.Id, Line("Concrete", "2500")), CancellationToken.None);
        var staleSubmit = await flow.Quotations.SubmitAsync(Pm("usr_pm_a"), quoted.Quotation!.Id, 99, null, CancellationToken.None);
        var submitted = await flow.Quotations.SubmitAsync(Pm("usr_pm_a"), quoted.Quotation.Id, 1, null, CancellationToken.None);
        var repeatedSubmit = await flow.Quotations.SubmitAsync(Pm("usr_pm_a"), quoted.Quotation.Id, 1, null, CancellationToken.None);
        var staleEdit = await flow.Quotations.ReplaceDraftAsync(Pm("usr_pm_a"), quoted.Quotation.Id, Quote(invitation.Id, Line("Changed", "9999")), 2, CancellationToken.None);
        var foreignCompare = await flow.Comparison.CompareAsync(Owner("usr_other"), projectId, null, CancellationToken.None);
        var contractorCompare = await flow.Comparison.CompareAsync(Pm("usr_pm_b"), projectId, null, CancellationToken.None);
        var forgedOwner = await flow.Drafts.CreateAsync(Owner(), new DraftCreateInput("House", "Colombo", "Borella", "Residential", null, "usr_other"), Now, CancellationToken.None);
        var uninvited = await flow.Invitations.ReadOwnAsync(Pm("usr_pm_b"), invitation.Id, CancellationToken.None);
        var anonymous = await flow.Drafts.CreateAsync(null, Draft("House"), Now, CancellationToken.None);

        Assert.NotEqual(projectId, again.Project!.Id);
        Assert.Equal(InvitationFailures.DuplicateFirm, repeatedIssue.Failure);
        Assert.Null(repeatedIssue.Invitations);
        Assert.Equal(InvitationFailures.InvalidTransition, repeatedAccept.Failure);
        Assert.Equal(QuotationFailures.StaleVersion, staleSubmit.Failure);
        Assert.Equal(QuotationStatuses.Submitted, submitted.Quotation!.Status);
        Assert.Equal(QuotationFailures.Immutable, repeatedSubmit.Failure);
        Assert.Equal(QuotationFailures.Immutable, staleEdit.Failure);
        Assert.Equal(ComparisonFailures.NotOwner, foreignCompare.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, contractorCompare.Failure);
        Assert.Null(foreignCompare.Bids);
        Assert.DoesNotContain("2500", foreignCompare.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Concrete", contractorCompare.Message, StringComparison.Ordinal);
        Assert.Equal(DraftFailures.ClientOwnerRejected, forgedOwner.Failure);
        Assert.Equal(InvitationFailures.NotFound, uninvited.Failure);
        Assert.DoesNotContain("House", uninvited.Message, StringComparison.Ordinal);
        Assert.Equal(DraftFailures.Unauthenticated, anonymous.Failure);
        Assert.Single(flow.Ledger.Invitations);
        Assert.Equal(2500, flow.Ledger.Lines.Single().AmountMinorUnits);
    }

    [Fact]
    public async Task A_revoked_membership_cannot_respond_and_a_past_deadline_is_stored_unchanged()
    {
        var flow = Flow();
        var created = await flow.Drafts.CreateAsync(Owner(), Draft("House"), Now, CancellationToken.None);
        var past = await flow.Invitations.IssueAsync(
            Owner(),
            Issue(created.Project!.Id, InvitationKinds.DirectQuotation, ["org_a"], new DateOnly(2026, 1, 1)),
            CancellationToken.None);
        flow.Ledger.Memberships.Single(membership => membership.UserId == "usr_pm_a").RevokedAt = Now;
        var revoked = await flow.Invitations.RespondAsync(
            Pm("usr_pm_a"),
            new InvitationResponseInput(past.Invitations!.Single().Id, InvitationDecisions.Accept, null, null),
            CancellationToken.None);

        Assert.True(past.Succeeded);
        Assert.Equal(new DateOnly(2026, 1, 1), past.Invitations!.Single().SubmissionDeadline);
        Assert.Equal(InvitationFailures.NotFound, revoked.Failure);
        Assert.Equal("Invited", flow.Ledger.Invitations.Single().Status);
        Assert.DoesNotContain("House", revoked.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_repeated_create_with_the_same_server_id_does_not_return_the_stored_draft()
    {
        var ledger = new TenderLedger();
        var drafts = new OwnerDraftApplicationService(ledger, new RepeatingDraftIds());
        var first = await drafts.CreateAsync(Owner(), Draft("Secret house"), Now, CancellationToken.None);
        var second = await drafts.CreateAsync(Owner(), Draft("Other house"), Now, CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.Equal(DraftFailures.IdConflict, second.Failure);
        Assert.Null(second.Project);
        Assert.DoesNotContain("Secret house", second.Message, StringComparison.Ordinal);
        Assert.Equal("Secret house", ledger.Projects.Single().Title);
    }

    private static Workflow Flow()
    {
        var ledger = new TenderLedger();
        var clock = new FixedClock(Now);
        return new Workflow(
            ledger,
            new OwnerDraftApplicationService(ledger, new GuidDraftIdGenerator()),
            new PrivateInvitationApplicationService(ledger, new GuidPrivateInvitationIdGenerator(), clock),
            new QuotationApplicationService(ledger, new GuidQuotationIdGenerator(), clock),
            new OwnerQuoteComparisonService(ledger));
    }

    private static ActorContext Owner(string userId = "usr_owner") => new() { UserId = userId, Role = ActorRole.Owner };

    private static ActorContext Pm(string userId) => new() { UserId = userId, Role = ActorRole.ContractorPm, OrganisationId = "org_client" };

    private static DraftCreateInput Draft(string title) => new(title, "Colombo", "Borella", "Residential", null, null);

    private static InvitationIssueInput Issue(string projectId, string kind, IReadOnlyList<string> organisations, DateOnly deadline) =>
        new(projectId, kind, organisations, deadline, null, null);

    private static QuotationDraftInput Quote(string invitationId, params QuotationLineInput[] lines) =>
        new(invitationId, null, null, 8, "Monthly", 14, new DateOnly(2026, 12, 1), new DateOnly(2027, 8, 1), lines);

    private static QuotationLineInput Line(string description, string? amount) =>
        new("A", description, "m3", "1", null, amount, false, 0);

    private sealed record Workflow(
        TenderLedger Ledger,
        OwnerDraftApplicationService Drafts,
        PrivateInvitationApplicationService Invitations,
        QuotationApplicationService Quotations,
        OwnerQuoteComparisonService Comparison);

    private sealed class FixedClock(DateTimeOffset now) : IInvitationClock
    {
        public DateTimeOffset UtcNow => now;
    }

    private sealed class RepeatingDraftIds : IDraftIdGenerator
    {
        public string NewProjectId() => "prj_" + new string('a', 32);

        public string NewProjectCode() => new string('b', 32);
    }

    private sealed class TenderLedger : IOwnerDraftStore, IPrivateInvitationStore, IQuotationStore, IOwnerQuoteComparisonStore
    {
        public List<Project> Projects { get; } = [];

        public List<Organisation> Organisations { get; } =
        [
            Firm("org_a"),
            Firm("org_b"),
            Firm("org_c"),
            Firm("org_expired", new DateOnly(2026, 1, 1))
        ];

        public List<OrganisationMembership> Memberships { get; } =
        [
            Member("usr_pm_a", "org_a"),
            Member("usr_pm_b", "org_b"),
            Member("usr_pm_c", "org_c")
        ];

        public List<TenderRound> Rounds { get; } = [];

        public List<TenderInvitation> Invitations { get; } = [];

        public List<Quotation> Quotations { get; } = [];

        public List<QuotationLineItem> Lines { get; } = [];

        public Task<Project?> FindAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(Projects.FirstOrDefault(project => project.Id == projectId));

        public Task<bool> InsertIfAbsentAsync(Project project, CancellationToken cancellationToken)
        {
            if (Projects.Any(existing => existing.Id == project.Id))
            {
                return Task.FromResult(false);
            }

            Projects.Add(project);
            return Task.FromResult(true);
        }

        public Task UpdateAsync(Project project, long originalRowVersion, CancellationToken cancellationToken)
        {
            var current = Projects.FirstOrDefault(existing => existing.Id == project.Id);
            if (current is null || current.RowVersion != originalRowVersion)
            {
                throw new OwnerDraftConcurrencyConflictException();
            }

            Projects.Remove(current);
            Projects.Add(project);
            return Task.CompletedTask;
        }

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            FindAsync(projectId, cancellationToken);

        public Task<IReadOnlyList<Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(Organisations.Where(organisation => organisation.VerificationState == ContractorVerificationStates.Verified).ToArray());

        public Task<IReadOnlyList<Organisation>> FindOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(Organisations.Where(organisation => organisationIds.Contains(organisation.Id, StringComparer.Ordinal)).ToArray());

        public Task<IReadOnlyList<TenderInvitation>> ListProjectInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>(Invitations.Where(invitation => invitation.ProjectId == projectId).ToArray());

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult(Invitations.FirstOrDefault(invitation => invitation.Id == invitationId));

        public Task<TenderRound?> FindRoundAsync(string roundId, CancellationToken cancellationToken) =>
            Task.FromResult(Rounds.FirstOrDefault(round => round.Id == roundId));

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsForOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>(Invitations.Where(invitation => organisationIds.Contains(invitation.OrgId, StringComparer.Ordinal)).ToArray());

        public Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OrganisationMembership>>(Memberships.Where(membership => membership.UserId == userId).ToArray());

        public Task<InvitationPersistenceResult> InsertRoundAsync(TenderRound round, IReadOnlyList<TenderInvitation> invitations, CancellationToken cancellationToken)
        {
            if (invitations.Any(invitation => Invitations.Any(existing =>
                    existing.ProjectId == invitation.ProjectId && existing.OrgId == invitation.OrgId)))
            {
                return Task.FromResult(InvitationPersistenceResult.DuplicateFirm);
            }

            if (Rounds.Any(existing => existing.Id == round.Id)
                || invitations.Any(invitation => Invitations.Any(existing => existing.Id == invitation.Id || existing.TenderRefNo == invitation.TenderRefNo)))
            {
                return Task.FromResult(InvitationPersistenceResult.NotStored);
            }

            Rounds.Add(round);
            Invitations.AddRange(invitations);
            return Task.FromResult(InvitationPersistenceResult.Stored);
        }

        public Task<TenderInvitationDocument?> FindDocumentAsync(string documentId, CancellationToken cancellationToken) =>
            Task.FromResult<TenderInvitationDocument?>(null);

        public Task<bool> CommitResponseAsync(TenderInvitation updated, string expectedStatus, CancellationToken cancellationToken)
        {
            var current = Invitations.FirstOrDefault(invitation => invitation.Id == updated.Id);
            if (current is null || current.Status != expectedStatus || current.SubmittedQuotationId is not null)
            {
                return Task.FromResult(false);
            }

            current.Status = updated.Status;
            current.AcceptedAt = updated.AcceptedAt;
            current.DeclinedReason = updated.DeclinedReason;
            current.UpdatedAt = updated.UpdatedAt;
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<Quotation>> ListForInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Quotation>>(Quotations.Where(quotation => quotation.TenderInvitationId == invitationId).ToArray());

        public Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult(Quotations.FirstOrDefault(quotation => quotation.Id == quotationId));

        public Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QuotationLineItem>>(Lines.Where(line => line.QuotationId == quotationId).ToArray());

        public Task<QuotationPersistenceResult> InsertAsync(Quotation quotation, IReadOnlyList<QuotationLineItem> lines, CancellationToken cancellationToken)
        {
            if (Quotations.Any(existing =>
                    existing.Id == quotation.Id
                    || existing.QuotationRefNo == quotation.QuotationRefNo
                    || (existing.TenderInvitationId == quotation.TenderInvitationId && existing.VersionNo == quotation.VersionNo)))
            {
                return Task.FromResult(QuotationPersistenceResult.NotStored);
            }

            Quotations.Add(quotation);
            Lines.AddRange(lines);
            return Task.FromResult(QuotationPersistenceResult.Stored);
        }

        public Task<bool> ReplaceDraftAsync(Quotation quotation, IReadOnlyList<QuotationLineItem> lines, long expectedRowVersion, CancellationToken cancellationToken)
        {
            var current = Quotations.FirstOrDefault(existing => existing.Id == quotation.Id);
            if (current is null || current.Status != QuotationStatuses.Draft || current.RowVersion != expectedRowVersion)
            {
                return Task.FromResult(false);
            }

            Lines.RemoveAll(line => line.QuotationId == current.Id);
            Lines.AddRange(lines);
            current.TotalBidMinorUnits = quotation.TotalBidMinorUnits;
            current.RowVersion = quotation.RowVersion;
            current.UpdatedAt = quotation.UpdatedAt;
            current.PaymentTermsText = quotation.PaymentTermsText;
            current.ProposedDurationMonths = quotation.ProposedDurationMonths;
            current.ValidityDays = quotation.ValidityDays;
            return Task.FromResult(true);
        }

        public Task<bool> SubmitAsync(string quotationId, long expectedRowVersion, DateTimeOffset submittedAt, string submittedByUserId, CancellationToken cancellationToken)
        {
            var current = Quotations.FirstOrDefault(quotation => quotation.Id == quotationId);
            if (current is null || current.Status != QuotationStatuses.Draft || current.RowVersion != expectedRowVersion || current.SubmittedAt is not null)
            {
                return Task.FromResult(false);
            }

            current.Status = QuotationStatuses.Submitted;
            current.SubmittedAt = submittedAt;
            current.SubmittedByUserId = submittedByUserId;
            current.UpdatedAt = submittedAt;
            current.RowVersion = expectedRowVersion + 1;
            return Task.FromResult(true);
        }

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            ListProjectInvitationsAsync(projectId, cancellationToken);

        public Task<IReadOnlyList<Quotation>> ListQuotationsAsync(IReadOnlyCollection<string> invitationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Quotation>>(Quotations.Where(quotation => invitationIds.Contains(quotation.TenderInvitationId, StringComparer.Ordinal)).ToArray());

        public Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(IReadOnlyCollection<string> quotationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QuotationLineItem>>(Lines.Where(line => quotationIds.Contains(line.QuotationId, StringComparer.Ordinal)).ToArray());

        public Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            FindOrganisationsAsync(organisationIds, cancellationToken);

        private static Organisation Firm(string id, DateOnly? expiry = null) => new()
        {
            Id = id,
            OwnerPmUserId = "usr_hidden_" + id,
            LegalName = "Legal " + id,
            TradingName = "Trade " + id,
            BusinessRegNo = "PV-" + id,
            CidaGrade = "CIDA C1",
            LocationSummary = "Colombo",
            HeadOfficeAddress = "Hidden",
            ServiceCategories = ["Residential"],
            ServiceDistricts = ["Colombo"],
            VerificationState = ContractorVerificationStates.Verified,
            VerificationExpiresAt = expiry,
            CreatedAt = Now
        };

        private static OrganisationMembership Member(string userId, string orgId) => new()
        {
            Id = "mem_" + userId,
            OrgId = orgId,
            UserId = userId,
            MembershipRole = "ContractorPM",
            Status = "Active",
            CreatedAt = Now
        };
    }
}
