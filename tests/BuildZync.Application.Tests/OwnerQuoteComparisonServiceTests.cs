using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Tests;

public class OwnerQuoteComparisonServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task The_owner_sees_submitted_bids_without_award_or_invitation_mutation()
    {
        var invitation = Invite("tin_a", "org_a");
        var project = Project();
        var quotation = Quote("qte_a", "tin_a", "org_a", QuotationStatuses.Submitted, 2500, Now);
        var line = Line("qli_a", "qte_a", 2500);
        var store = new MemoryStore
        {
            Project = project,
            Invitations = [invitation, Invite("tin_b", "org_b")],
            Quotations = [quotation, Quote("qte_b", "tin_b", "org_b", QuotationStatuses.Draft, 424242, null)],
            Lines = [line, Line("qli_b", "qte_b", 424242)],
            Organisations = [Org("org_a"), Org("org_b")]
        };
        var service = new OwnerQuoteComparisonService(store);

        var compared = await service.CompareAsync(Owner(), "prj_owned", null, CancellationToken.None);

        Assert.NotNull(compared.Bids);
        Assert.Equal("qte_a", compared.Bids[0].QuotationId);
        Assert.Null(compared.Bids[1].QuotationId);
        Assert.Equal(2500, compared.Bids[0].TotalBidMinorUnits);
        Assert.False(compared.Bids[1].SelectionReady);
        Assert.Empty(compared.Bids[1].Lines);
        Assert.Equal("Accepted", invitation.Status);
        Assert.Null(invitation.SubmittedQuotationId);
        Assert.Equal("Draft", project.Status);
        Assert.Equal(QuotationStatuses.Submitted, quotation.Status);
        Assert.Equal(2500, line.AmountMinorUnits);
        Assert.Equal("Trade org_a", compared.Bids[0].TradingName);
        Assert.DoesNotContain(compared.Bids, bid => bid.TradingName == "Legal org_a");
    }

    [Fact]
    public async Task A_foreign_owner_contractor_and_anonymous_caller_do_not_receive_prices()
    {
        var store = new MemoryStore
        {
            Project = Project(),
            Invitations = [Invite("tin_a", "org_a")],
            Quotations = [Quote("qte_a", "tin_a", "org_a", QuotationStatuses.Submitted, 424242, Now)],
            Lines = [Line("qli_a", "qte_a", 424242)]
        };
        var service = new OwnerQuoteComparisonService(store);

        var foreign = await service.CompareAsync(Owner("usr_other"), "prj_owned", null, CancellationToken.None);
        var contractor = await service.CompareAsync(
            new ActorContext { UserId = "usr_pm", Role = ActorRole.ContractorPm, OrganisationId = "org_a" },
            "prj_owned",
            null,
            CancellationToken.None);
        var anonymous = await service.CompareAsync(null, "prj_owned", null, CancellationToken.None);
        var clientOwner = await service.CompareAsync(Owner(), "prj_owned", "usr_owner", CancellationToken.None);

        Assert.Equal(ComparisonFailures.NotOwner, foreign.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, contractor.Failure);
        Assert.Equal(ComparisonFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(ComparisonFailures.ClientOwnerRejected, clientOwner.Failure);
        Assert.Null(foreign.Bids);
        Assert.Equal(0, store.QuotationReads);
        Assert.DoesNotContain("424242", foreign.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret concrete", contractor.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_owner_reads_the_requested_submitted_version_and_nothing_is_written()
    {
        var invitation = Invite("tin_a", "org_a");
        var project = Project();
        var first = Quote("qte_v1", "tin_a", "org_a", QuotationStatuses.Submitted, 100, Now);
        first.VersionNo = 1;
        var draft = Quote("qte_v2", "tin_a", "org_a", QuotationStatuses.Draft, 9999, null);
        draft.VersionNo = 2;
        var zero = Line("qli_zero", "qte_v1", 0);
        var unpriced = Line("qli_null", "qte_v1", null);
        var hidden = Line("qli_draft", "qte_v2", 9999);
        hidden.Description = "Revised concrete";
        var store = new MemoryStore
        {
            Project = project,
            Invitations = [invitation],
            Rounds = [Round()],
            Quotations = [first, draft],
            Lines = [zero, unpriced, hidden],
            Organisations = [Org("org_a")]
        };
        var service = new OwnerQuoteComparisonService(store);

        var detail = await service.ReadSubmittedAsync(Owner(), "qte_v1", null, CancellationToken.None);

        Assert.NotNull(detail.Detail);
        Assert.Equal(1, detail.Detail.VersionNo);
        Assert.Equal(100, detail.Detail.TotalBidMinorUnits);
        Assert.Equal("Trade org_a", detail.Detail.TradingName);
        Assert.Equal(0, detail.Detail.Lines.Single(line => line.LineId == "qli_zero").AmountMinorUnits);
        Assert.Null(detail.Detail.Lines.Single(line => line.LineId == "qli_null").AmountMinorUnits);
        Assert.DoesNotContain(detail.Detail.Lines, line => line.Description == "Revised concrete");
        Assert.Equal(QuotationStatuses.Submitted, first.Status);
        Assert.Equal(QuotationStatuses.Draft, draft.Status);
        Assert.Equal("Draft", project.Status);
        Assert.Null(invitation.SubmittedQuotationId);
        Assert.Equal(0, store.Writes);
        Assert.Equal("Accepted", invitation.Status);
    }

    [Fact]
    public async Task A_draft_foreign_owner_and_other_roles_receive_no_quotation_body()
    {
        var draft = Quote("qte_v2", "tin_a", "org_a", QuotationStatuses.Draft, 424242, null);
        var store = new MemoryStore
        {
            Project = Project(),
            Invitations = [Invite("tin_a", "org_a")],
            Rounds = [Round()],
            Quotations = [draft, Quote("qte_v1", "tin_a", "org_a", QuotationStatuses.Submitted, 100, Now)],
            Lines = [Line("qli_draft", "qte_v2", 424242)],
            Organisations = [Org("org_a")]
        };
        var service = new OwnerQuoteComparisonService(store);

        var hiddenDraft = await service.ReadSubmittedAsync(Owner(), "qte_v2", null, CancellationToken.None);
        var foreign = await service.ReadSubmittedAsync(Owner("usr_other"), "qte_v1", null, CancellationToken.None);
        var contractor = await service.ReadSubmittedAsync(
            new ActorContext { UserId = "usr_pm", Role = ActorRole.ContractorPm, OrganisationId = "org_a" },
            "qte_v1",
            null,
            CancellationToken.None);
        var supervisor = await service.ReadSubmittedAsync(
            new ActorContext { UserId = "usr_sup", Role = ActorRole.SiteSupervisor },
            "qte_v1",
            null,
            CancellationToken.None);
        var admin = await service.ReadSubmittedAsync(
            new ActorContext { UserId = "usr_admin", Role = ActorRole.PlatformAdmin },
            "qte_v1",
            null,
            CancellationToken.None);
        var anonymous = await service.ReadSubmittedAsync(null, "qte_v1", null, CancellationToken.None);
        var broken = await service.ReadSubmittedAsync(Owner(), "qte_missing", null, CancellationToken.None);

        Assert.Equal(ComparisonFailures.NotFound, hiddenDraft.Failure);
        Assert.Equal(ComparisonFailures.NotOwner, foreign.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, contractor.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, supervisor.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, admin.Failure);
        Assert.Equal(ComparisonFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(ComparisonFailures.NotFound, broken.Failure);
        Assert.Null(hiddenDraft.Detail);
        Assert.Null(foreign.Detail);
        Assert.Null(contractor.Detail);
        Assert.Equal(0, store.LineReads);
        Assert.Equal(QuotationStatuses.Draft, draft.Status);
        Assert.DoesNotContain("424242", hiddenDraft.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Legal org_a", foreign.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret concrete", contractor.Message, StringComparison.Ordinal);
    }

    private static ActorContext Owner(string userId = "usr_owner") => new() { UserId = userId, Role = ActorRole.Owner };

    private static Project Project() => new()
    {
        Id = "prj_owned",
        OwnerUserId = "usr_owner",
        Title = "Secret title",
        ProjectCode = "code",
        ProjectType = "Residential",
        Location = "Colombo",
        District = "Colombo",
        Status = "Draft",
        CreatedAt = Now,
        UpdatedAt = Now
    };

    private static TenderInvitation Invite(string id, string orgId) => new()
    {
        Id = id,
        ProjectId = "prj_owned",
        OrgId = orgId,
        InvitedByUserId = "usr_owner",
        TenderTitle = "Secret title",
        TenderRefNo = "tnd_" + id,
        Status = "Accepted",
        SubmissionDeadline = new DateOnly(2026, 12, 15),
        CreatedAt = Now,
        UpdatedAt = Now,
        TenderRoundId = "rnd_1"
    };

    private static Quotation Quote(string id, string invitationId, string orgId, string status, long total, DateTimeOffset? submittedAt) => new()
    {
        Id = id,
        TenderInvitationId = invitationId,
        ProjectId = "prj_owned",
        OrgId = orgId,
        SubmittedByUserId = "usr_pm",
        QuotationRefNo = "qref_" + id,
        TotalBidMinorUnits = total,
        ProposedDurationMonths = 8,
        PaymentTermsText = "Monthly",
        ValidityDays = 14,
        Status = status,
        CreatedAt = Now,
        UpdatedAt = Now,
        VersionNo = 1,
        ProposedStartDate = new DateOnly(2026, 12, 1),
        EstimatedCompletionDate = new DateOnly(2027, 8, 1),
        SubmittedAt = submittedAt,
        RowVersion = 2
    };

    private static QuotationLineItem Line(string id, string quotationId, long? amount) => new()
    {
        Id = id,
        QuotationId = quotationId,
        ItemCode = "A",
        Description = "Secret concrete",
        Unit = "m3",
        Quantity = 1,
        AmountMinorUnits = amount,
        SortOrder = 0
    };

    private static TenderRound Round() => new()
    {
        Id = "rnd_1",
        ProjectId = "prj_owned",
        OwnerUserId = "usr_owner",
        Kind = "DirectQuotation",
        Status = "Open",
        CreatedAt = Now
    };

    private static Organisation Org(string id) => new()
    {
        Id = id,
        OwnerPmUserId = "usr_hidden",
        LegalName = "Legal " + id,
        TradingName = "Trade " + id,
        BusinessRegNo = "PV",
        CidaGrade = "CIDA C1",
        LocationSummary = "Colombo",
        HeadOfficeAddress = "Hidden",
        ServiceCategories = ["Residential"],
        ServiceDistricts = ["Colombo"],
        VerificationState = "Verified",
        CreatedAt = Now
    };

    private sealed class MemoryStore : IOwnerQuoteComparisonStore
    {
        public Project? Project { get; set; }

        public List<TenderInvitation> Invitations { get; set; } = [];

        public List<TenderRound> Rounds { get; set; } = [];

        public List<Quotation> Quotations { get; set; } = [];

        public List<QuotationLineItem> Lines { get; set; } = [];

        public List<Organisation> Organisations { get; set; } = [];

        public int QuotationReads { get; private set; }

        public int LineReads { get; private set; }

        public int Writes => 0;

        public Task<Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(Project?.Id == projectId ? Project : null);

        public Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult(Quotations.FirstOrDefault(quotation => quotation.Id == quotationId));

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult(Invitations.FirstOrDefault(invitation => invitation.Id == invitationId));

        public Task<TenderRound?> FindRoundAsync(string roundId, CancellationToken cancellationToken) =>
            Task.FromResult(Rounds.FirstOrDefault(round => round.Id == roundId));

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>(Invitations.Where(invitation => invitation.ProjectId == projectId).ToArray());

        public Task<IReadOnlyList<Quotation>> ListQuotationsAsync(
            IReadOnlyCollection<string> invitationIds,
            CancellationToken cancellationToken)
        {
            QuotationReads++;
            return Task.FromResult<IReadOnlyList<Quotation>>(Quotations.Where(quotation => invitationIds.Contains(quotation.TenderInvitationId)).ToArray());
        }

        public Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(
            IReadOnlyCollection<string> quotationIds,
            CancellationToken cancellationToken)
        {
            LineReads++;
            return Task.FromResult<IReadOnlyList<QuotationLineItem>>(Lines.Where(line => quotationIds.Contains(line.QuotationId)).ToArray());
        }

        public Task<IReadOnlyList<Organisation>> ListOrganisationsAsync(
            IReadOnlyCollection<string> organisationIds,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>(Organisations.Where(organisation => organisationIds.Contains(organisation.Id)).ToArray());
    }
}
