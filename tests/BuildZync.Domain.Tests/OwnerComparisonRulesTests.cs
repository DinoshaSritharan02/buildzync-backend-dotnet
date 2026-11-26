using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Tests;

public class OwnerComparisonRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void The_latest_submitted_version_is_shown_and_its_open_draft_is_not()
    {
        var first = Quote("qte_v1", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 1000, Now);
        var draft = Quote("qte_v2", "tin_a", "org_a", 2, QuotationStatuses.Draft, 9999, null);
        var lines = new[]
        {
            Line("qli_old", "qte_v1", "Old concrete", 1000, null),
            Line("qli_new", "qte_v2", "Secret draft", 9999, null)
        };

        var compared = OwnerComparisonRules.Compare(
            Owner(), Project(), [Invite("tin_a", "org_a", "rnd_1")], [first, draft], lines, [Org("org_a")], null);

        var bid = Assert.Single(compared.Bids!);
        Assert.True(bid.SelectionReady);
        Assert.Equal(1, bid.VersionNo);
        Assert.Equal("qte_v1", bid.QuotationId);
        Assert.Equal("Old concrete", Assert.Single(bid.Lines).Description);
        Assert.Equal(1000, first.TotalBidMinorUnits);
        Assert.Equal(QuotationStatuses.Draft, draft.Status);
        Assert.Equal(9999, lines[1].AmountMinorUnits);
    }

    [Fact]
    public void Two_submitted_versions_use_the_newer_version_and_its_own_lines()
    {
        var first = Quote("qte_v1", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 1000, Now);
        var second = Quote("qte_v2", "tin_a", "org_a", 2, QuotationStatuses.Submitted, 1800, Now.AddHours(1));
        var lines = new[]
        {
            Line("qli_old", "qte_v1", "Old concrete", 1000, null),
            Line("qli_new", "qte_v2", "Revised concrete", 0, null)
        };

        var bid = Assert.Single(OwnerComparisonRules.Compare(
            Owner(), Project(), [Invite("tin_a", "org_a", "rnd_1")], [second, first], lines, [Org("org_a")], null).Bids!);

        Assert.Equal(2, bid.VersionNo);
        Assert.Equal(1800, bid.TotalBidMinorUnits);
        var shown = Assert.Single(bid.Lines);
        Assert.Equal("Revised concrete", shown.Description);
        Assert.Equal(0, shown.AmountMinorUnits);
        Assert.Null(shown.RateMinorUnits);
        Assert.False(bid.HasUnpricedLines);
        Assert.False(bid.StoredTotalMatchesPricedLines);
    }

    [Fact]
    public void Null_amounts_stay_null_and_an_overflowing_sum_does_not_replace_the_stored_total()
    {
        var quotation = Quote("qte_a", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 50, Now);
        var lines = new[]
        {
            Line("qli_zero", "qte_a", "Zero", 0, "0"),
            Line("qli_open", "qte_a", "Unpriced", null, null),
            Line("qli_high", "qte_a", "High", 4611686018427387904, null),
            Line("qli_higher", "qte_a", "Higher", 4611686018427387904, null)
        };

        var bid = Assert.Single(OwnerComparisonRules.Compare(
            Owner(), Project(), [Invite("tin_a", "org_a", "rnd_1")], [quotation], lines, [Org("org_a")], null).Bids!);

        Assert.Equal(0, bid.Lines.Single(line => line.Description == "Zero").AmountMinorUnits);
        Assert.Null(bid.Lines.Single(line => line.Description == "Unpriced").AmountMinorUnits);
        Assert.True(bid.HasUnpricedLines);
        Assert.False(bid.StoredTotalMatchesPricedLines);
        Assert.Equal(50, bid.TotalBidMinorUnits);
    }

    [Fact]
    public void No_invitations_and_an_unsubmitted_invitation_expose_no_prices()
    {
        var empty = OwnerComparisonRules.Compare(Owner(), Project(), [], [], [], [], null);
        Assert.True(empty.Succeeded);
        Assert.Empty(empty.Bids!);

        var draft = Quote("qte_b", "tin_b", "org_b", 1, QuotationStatuses.Draft, 424242, null);
        var compared = OwnerComparisonRules.Compare(
            Owner(),
            Project(),
            [Invite("tin_b", "org_b", "rnd_1")],
            [draft],
            [Line("qli_b", "qte_b", "Secret concrete", 424242, null)],
            [Org("org_b")],
            null);

        var bid = Assert.Single(compared.Bids!);
        Assert.False(bid.SelectionReady);
        Assert.Null(bid.QuotationId);
        Assert.Empty(bid.Lines);
        Assert.Equal(QuotationStatuses.Draft, draft.Status);
        Assert.Equal(424242, draft.TotalBidMinorUnits);
    }

    [Fact]
    public void Partial_submissions_keep_each_round_and_hide_draft_prices()
    {
        var invitations = new[]
        {
            Invite("tin_b", "org_b", "rnd_1"),
            Invite("tin_a", "org_a", "rnd_1"),
            Invite("tin_c", "org_c", "rnd_1"),
            Invite("tin_a2", "org_a", "rnd_2")
        };
        var submitted = Quote("qte_a", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 2500, Now);
        submitted.SubmittedByUserId = "usr_pm_a";
        var otherRound = Quote("qte_a2", "tin_a2", "org_a", 1, QuotationStatuses.Submitted, 900, Now);
        var draftOnly = Quote("qte_b", "tin_b", "org_b", 1, QuotationStatuses.Draft, 424242, null);
        var foreignProject = Quote("qte_foreign", "tin_c", "org_c", 1, QuotationStatuses.Submitted, 777, Now);
        foreignProject.ProjectId = "prj_other";

        var compared = OwnerComparisonRules.Compare(
            Owner(),
            Project(),
            invitations,
            [submitted, otherRound, draftOnly, foreignProject],
            [Line("qli_a", "qte_a", "Visible", 2500, null), Line("qli_secret", "qte_b", "Secret concrete", 424242, null)],
            [Org("org_a"), Org("org_b"), Org("org_c")],
            null);

        Assert.Equal(["org_a", "org_b", "org_c", "org_a"], compared.Bids!.Select(bid => bid.OrganisationId).ToArray());
        Assert.Equal(["rnd_1", "rnd_1", "rnd_1", "rnd_2"], compared.Bids!.Select(bid => bid.TenderRoundId).ToArray());
        Assert.Equal("qte_a", compared.Bids![0].QuotationId);
        Assert.False(compared.Bids[1].SelectionReady);
        Assert.Empty(compared.Bids[1].Lines);
        Assert.Null(compared.Bids[2].QuotationId);
        Assert.Equal("qte_a2", compared.Bids[3].QuotationId);
        Assert.Equal("usr_pm_a", compared.Bids[0].SubmittedByUserId);
        Assert.DoesNotContain(compared.Bids.SelectMany(bid => bid.Lines), line => line.Description == "Secret concrete");
    }

    [Fact]
    public void Another_owner_and_a_contractor_receive_no_commercial_body()
    {
        var quotation = Quote("qte_a", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 424242, Now);
        var lines = new[] { Line("qli_a", "qte_a", "Secret concrete", 424242, null) };

        var foreign = OwnerComparisonRules.Compare(
            Owner("usr_other"), Project(), [Invite("tin_a", "org_a", "rnd_1")], [quotation], lines, [Org("org_a")], null);
        var contractor = OwnerComparisonRules.Compare(
            new InvitationActor("usr_pm", AccountCategories.ContractorPm, true),
            Project(),
            [Invite("tin_a", "org_a", "rnd_1")],
            [quotation],
            lines,
            [Org("org_a")],
            null);
        var anonymous = OwnerComparisonRules.Compare(
            new InvitationActor(null, null, false), Project(), [Invite("tin_a", "org_a", "rnd_1")], [quotation], lines, [Org("org_a")], null);

        var supervisor = OwnerComparisonRules.Compare(
            new InvitationActor("usr_sup", AccountCategories.SiteSupervisor, true),
            Project(), [Invite("tin_a", "org_a", "rnd_1")], [quotation], lines, [Org("org_a")], null);
        var admin = OwnerComparisonRules.Compare(
            new InvitationActor("usr_admin", AccountCategories.PlatformAdmin, true),
            Project(), [Invite("tin_a", "org_a", "rnd_1")], [quotation], lines, [Org("org_a")], null);

        Assert.Equal(ComparisonFailures.NotOwner, foreign.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, contractor.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, supervisor.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, admin.Failure);
        Assert.Equal(ComparisonFailures.Unauthenticated, anonymous.Failure);
        Assert.Null(foreign.Bids);
        Assert.Null(supervisor.Bids);
        Assert.Null(admin.Bids);
        Assert.DoesNotContain("424242", foreign.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret concrete", contractor.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            typeof(ComparedBid).GetProperties(),
            property => property.Name is "Margin" or "Wage" or "Rank" or "Score" or "Vault");
    }

    [Fact]
    public void The_owner_detail_returns_only_the_requested_submitted_version()
    {
        var invitation = Invite("tin_a", "org_a", "rnd_1");
        var round = Round();
        var project = Project();
        var organisation = Org("org_a");
        var submitted = Quote("qte_v1", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 100, Now);
        var newer = Quote("qte_v2", "tin_a", "org_a", 2, QuotationStatuses.Submitted, 0, Now);
        var draft = Quote("qte_v3", "tin_a", "org_a", 3, QuotationStatuses.Draft, 9999, null);
        var lines = new[]
        {
            Line("qli_old", "qte_v1", "Old concrete", null, null),
            Line("qli_zero", "qte_v2", "Priced zero", 0, null),
            Line("qli_draft", "qte_v3", "Revised concrete", 9999, null),
            Line("qli_other", "qte_other", "Foreign concrete", 424242, null)
        };

        var first = OwnerComparisonRules.ReadSubmitted(
            Owner(), "qte_v1", submitted, invitation, round, project, lines, organisation, null);
        var second = OwnerComparisonRules.ReadSubmitted(
            Owner(), "qte_v2", newer, invitation, round, project, lines, organisation, null);
        var hidden = OwnerComparisonRules.ReadSubmitted(
            Owner(), "qte_v3", draft, invitation, round, project, lines, organisation, null);
        submitted.ProjectId = "prj_other";
        var broken = OwnerComparisonRules.ReadSubmitted(
            Owner(), "qte_v1", submitted, invitation, round, project, lines, organisation, null);

        Assert.NotNull(first.Detail);
        Assert.Equal(1, first.Detail.VersionNo);
        Assert.Equal("Old concrete", Assert.Single(first.Detail.Lines).Description);
        Assert.Null(first.Detail.Lines[0].AmountMinorUnits);
        Assert.Equal("Trade org_a", first.Detail.TradingName);
        Assert.NotNull(second.Detail);
        Assert.Equal(0, Assert.Single(second.Detail.Lines).AmountMinorUnits);
        Assert.Equal(ComparisonFailures.NotFound, hidden.Failure);
        Assert.Null(hidden.Detail);
        Assert.Equal(ComparisonFailures.NotFound, broken.Failure);
        Assert.Equal(QuotationStatuses.Submitted, submitted.Status);
        Assert.Equal(QuotationStatuses.Draft, draft.Status);
        Assert.DoesNotContain("9999", hidden.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Legal org_a", first.Detail.TradingName, StringComparison.Ordinal);
        Assert.DoesNotContain(
            typeof(ComparedBid).GetProperties(),
            property => property.Name is "Margin" or "Wage" or "Vault" or "LegalName");
    }

    [Fact]
    public void Detail_denies_another_owner_and_non_owner_roles_without_a_body()
    {
        var quotation = Quote("qte_a", "tin_a", "org_a", 1, QuotationStatuses.Submitted, 424242, Now);
        var lines = new[] { Line("qli_a", "qte_a", "Secret concrete", 424242, null) };
        var invitation = Invite("tin_a", "org_a", "rnd_1");
        var round = Round();
        var project = Project();

        var foreign = OwnerComparisonRules.ReadSubmitted(
            Owner("usr_other"), "qte_a", quotation, invitation, round, project, lines, Org("org_a"), null);
        var contractor = OwnerComparisonRules.ReadSubmitted(
            new InvitationActor("usr_pm", AccountCategories.ContractorPm, true),
            "qte_a", quotation, invitation, round, project, lines, Org("org_a"), null);
        var supervisor = OwnerComparisonRules.ReadSubmitted(
            new InvitationActor("usr_sup", AccountCategories.SiteSupervisor, true),
            "qte_a", quotation, invitation, round, project, lines, Org("org_a"), null);
        var admin = OwnerComparisonRules.ReadSubmitted(
            new InvitationActor("usr_admin", AccountCategories.PlatformAdmin, true),
            "qte_a", quotation, invitation, round, project, lines, Org("org_a"), null);
        var anonymous = OwnerComparisonRules.ReadSubmitted(
            new InvitationActor(null, null, false),
            "qte_a", quotation, invitation, round, project, lines, Org("org_a"), null);

        Assert.Equal(ComparisonFailures.NotOwner, foreign.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, contractor.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, supervisor.Failure);
        Assert.Equal(ComparisonFailures.WrongRole, admin.Failure);
        Assert.Equal(ComparisonFailures.Unauthenticated, anonymous.Failure);
        Assert.Null(foreign.Detail);
        Assert.Null(supervisor.Detail);
        Assert.Null(admin.Detail);
        Assert.DoesNotContain("424242", foreign.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret concrete", contractor.Message, StringComparison.Ordinal);
        Assert.Equal(QuotationStatuses.Submitted, quotation.Status);
    }

    private static InvitationActor Owner(string userId = "usr_owner") =>
        new(userId, AccountCategories.ProjectOwner, true);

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

    private static TenderRound Round() => new()
    {
        Id = "rnd_1",
        ProjectId = "prj_owned",
        OwnerUserId = "usr_owner",
        Kind = "DirectQuotation",
        Status = "Open",
        CreatedAt = Now
    };

    private static TenderInvitation Invite(string id, string orgId, string roundId) => new()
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
        TenderRoundId = roundId
    };

    private static Quotation Quote(string id, string invitationId, string orgId, int version, string status, long total, DateTimeOffset? submittedAt) => new()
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
        UpdatedAt = submittedAt ?? Now,
        VersionNo = version,
        ProposedStartDate = new DateOnly(2026, 12, 1),
        EstimatedCompletionDate = new DateOnly(2027, 8, 1),
        SubmittedAt = submittedAt,
        RowVersion = 2
    };

    private static QuotationLineItem Line(string id, string quotationId, string description, long? amount, string? rate) => new()
    {
        Id = id,
        QuotationId = quotationId,
        ItemCode = "A",
        Description = description,
        Unit = "m3",
        Quantity = 1,
        RateMinorUnits = rate is null ? null : long.Parse(rate),
        AmountMinorUnits = amount,
        SortOrder = 0
    };

    private static Organisation Org(string id) => new()
    {
        Id = id,
        OwnerPmUserId = "usr_hidden",
        LegalName = "Legal " + id,
        TradingName = "Trade " + id,
        BusinessRegNo = "PV-" + id,
        CidaGrade = "CIDA C1",
        LocationSummary = "Colombo",
        HeadOfficeAddress = "Hidden",
        ServiceCategories = ["Residential"],
        ServiceDistricts = ["Colombo"],
        VerificationState = "Verified",
        CreatedAt = Now
    };
}
