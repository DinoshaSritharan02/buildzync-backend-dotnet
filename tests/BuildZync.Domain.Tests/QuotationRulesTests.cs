using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Domain.Tests;

public class QuotationRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Priced_zero_and_unpriced_null_stay_distinct_and_the_total_adds_only_amounts()
    {
        var created = QuotationRules.Create(
            Pm(),
            Invite(),
            [Member()],
            [],
            Input(
            [
                Line("A", "0", "0"),
                Line("B", null, null),
                Line("C", "2500", null)
            ]),
            new SequenceIds(),
            Now);

        var lines = created.Lines!;
        Assert.Equal(0, lines[0].AmountMinorUnits);
        Assert.Null(lines[1].AmountMinorUnits);
        Assert.Null(lines[1].RateMinorUnits);
        Assert.Equal(2500, lines[2].AmountMinorUnits);
        Assert.Null(lines[2].RateMinorUnits);
        Assert.Equal(2500, created.Quotation!.TotalBidMinorUnits);
        Assert.Equal("prj_owned", created.Quotation.ProjectId);
        Assert.Equal(QuotationStatuses.Draft, created.Quotation.Status);
        Assert.Null(created.Quotation.SubmittedAt);
        Assert.Equal(14, created.Quotation.ValidityDays);
    }

    [Fact]
    public void A_rate_and_amount_are_stored_without_multiplying_the_quantity()
    {
        var created = QuotationRules.Create(
            Pm(),
            Invite(),
            [Member()],
            [],
            Input([Line("A", "100", "5", "2.50")]),
            new SequenceIds(),
            Now);

        var line = Assert.Single(created.Lines!);
        Assert.Equal(5, line.RateMinorUnits);
        Assert.Equal(100, line.AmountMinorUnits);
        Assert.Equal(2.50m, line.Quantity);
        Assert.Equal(100, created.Quotation!.TotalBidMinorUnits);
    }

    [Theory]
    [InlineData("-1", null)]
    [InlineData("1.5", null)]
    [InlineData("01", null)]
    [InlineData("9223372036854775808", null)]
    public void Malformed_or_negative_money_is_rejected(string? amount, string? rate)
    {
        var created = QuotationRules.Create(
            Pm(),
            Invite(),
            [Member()],
            [],
            Input([Line("A", amount, rate)]),
            new ThrowingIds(),
            Now);

        Assert.Equal(QuotationFailures.InvalidMoney, created.Failure);
        Assert.Null(created.Lines);
    }

    [Fact]
    public void A_rate_without_an_amount_and_an_overflowing_total_are_rejected()
    {
        var rateOnly = QuotationRules.Create(
            Pm(), Invite(), [Member()], [], Input([Line("A", null, "10")]), new ThrowingIds(), Now);
        var overflow = QuotationRules.Create(
            Pm(),
            Invite(),
            [Member()],
            [],
            Input([Line("A", "4611686018427387904", null), Line("B", "4611686018427387904", null)]),
            new SequenceIds(),
            Now);

        Assert.Equal(QuotationFailures.InvalidMoney, rateOnly.Failure);
        Assert.Equal(QuotationFailures.InvalidMoney, overflow.Failure);
        Assert.Null(overflow.Quotation);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.234")]
    [InlineData("1e2")]
    [InlineData("10000000000.00")]
    public void Invalid_quantities_are_rejected(string quantity)
    {
        var created = QuotationRules.Create(
            Pm(), Invite(), [Member()], [], Input([Line("A", "10", null, quantity)]), new ThrowingIds(), Now);

        Assert.Equal(QuotationFailures.InvalidMetadata, created.Failure);
        Assert.Null(created.Lines);
    }

    [Fact]
    public void Submitted_revisions_cannot_be_edited_and_a_new_version_does_not_replace_them()
    {
        var invitation = Invite();
        var submitted = QuotationRules.Submit(
            Pm(),
            invitation,
            DraftQuotation(),
            [Member()],
            null,
            1,
            Now);
        var blocked = QuotationRules.ReplaceDraft(
            Pm(),
            invitation,
            submitted.Quotation,
            [Member()],
            Input([Line("A", "999", null)]),
            2,
            new ThrowingIds(),
            Now);
        var lines = new[]
        {
            new QuotationLineItem
            {
                Id = "qli_old",
                QuotationId = submitted.Quotation!.Id,
                ItemCode = "A",
                Description = "Secret concrete",
                Unit = "m3",
                Quantity = 1,
                AmountMinorUnits = 2500,
                SortOrder = 0
            }
        };
        var revised = QuotationRules.Revise(
            Pm(), invitation, submitted.Quotation, lines, [submitted.Quotation], [Member()], null, new SequenceIds(), Now);

        Assert.Equal(QuotationStatuses.Submitted, submitted.Quotation.Status);
        Assert.Equal(QuotationFailures.Immutable, blocked.Failure);
        Assert.Null(blocked.Lines);
        Assert.Equal(2, revised.Quotation!.VersionNo);
        Assert.Equal(QuotationStatuses.Draft, revised.Quotation.Status);
        Assert.Equal(submitted.Quotation.Id, revised.Quotation.SupersedesQuotationId);
        Assert.Equal(2500, lines[0].AmountMinorUnits);
        Assert.Equal(QuotationStatuses.Submitted, submitted.Quotation.Status);
        Assert.NotEqual(submitted.Quotation.Id, revised.Quotation.Id);
    }

    [Fact]
    public void Another_firm_and_a_client_organisation_cannot_prepare_a_quotation()
    {
        var foreign = QuotationRules.Create(
            Pm(), Invite(), [Member("usr_pm", "org_b")], [], Input([Line("A", "10", null)]), new ThrowingIds(), Now);
        var client = QuotationRules.Create(
            Pm(),
            Invite(),
            [Member()],
            [],
            Input([Line("A", "10", null)]) with { ClientOrganisationId = "org_a" },
            new ThrowingIds(),
            Now);
        var declined = QuotationRules.Create(
            Pm(), Invite("Declined"), [Member()], [], Input([Line("A", "10", null)]), new ThrowingIds(), Now);
        var anonymous = QuotationRules.Create(
            new InvitationActor(null, null, false), Invite(), [], [], Input([Line("A", "10", null)]), new ThrowingIds(), Now);
        var owner = QuotationRules.Create(
            new InvitationActor("usr_owner", AccountCategories.ProjectOwner, true),
            Invite(),
            [Member()],
            [],
            Input([Line("A", "10", null)]),
            new ThrowingIds(),
            Now);

        Assert.Equal(QuotationFailures.NotFound, foreign.Failure);
        Assert.Equal(QuotationFailures.ClientOrganisationRejected, client.Failure);
        Assert.Equal(QuotationFailures.InvalidTransition, declined.Failure);
        Assert.Equal(QuotationFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(QuotationFailures.WrongRole, owner.Failure);
        Assert.Null(foreign.Lines);
        Assert.DoesNotContain("Secret concrete", foreign.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_different_active_pm_submit_records_the_submitting_actor()
    {
        var draft = DraftQuotation();
        draft.SubmittedByUserId = "usr_pm_author";
        var submitted = QuotationRules.Submit(
            new InvitationActor("usr_pm_sender", AccountCategories.ContractorPm, true),
            Invite(),
            draft,
            [Member("usr_pm_sender")],
            null,
            1,
            Now);

        Assert.True(submitted.Succeeded);
        Assert.Equal(QuotationStatuses.Submitted, submitted.Quotation!.Status);
        Assert.Equal("usr_pm_sender", submitted.Quotation.SubmittedByUserId);
        Assert.Equal("usr_pm_author", draft.SubmittedByUserId);
        Assert.Equal(QuotationStatuses.Draft, draft.Status);
        Assert.Null(draft.SubmittedAt);
    }

    private static QuotationDraftInput Input(IReadOnlyList<QuotationLineInput> lines) =>
        new("tin_a", null, null, 8, "Monthly progress claims", 14, new DateOnly(2026, 12, 1), new DateOnly(2027, 8, 1), lines);

    private static QuotationLineInput Line(string code, string? amount, string? rate, string quantity = "1") =>
        new(code, "Secret concrete", "m3", quantity, rate, amount, false, 0);

    private static InvitationActor Pm() => new("usr_pm", AccountCategories.ContractorPm, true);

    private static TenderInvitation Invite(string status = "Accepted") => new()
    {
        Id = "tin_a",
        ProjectId = "prj_owned",
        OrgId = "org_a",
        InvitedByUserId = "usr_owner",
        TenderTitle = "Secret title",
        TenderRefNo = "tnd_a",
        Status = status,
        SubmissionDeadline = new DateOnly(2026, 12, 15),
        CreatedAt = Now,
        UpdatedAt = Now,
        TenderRoundId = "rnd_a"
    };

    private static OrganisationMembership Member(string userId = "usr_pm", string orgId = "org_a") => new()
    {
        Id = "mem_" + orgId,
        OrgId = orgId,
        UserId = userId,
        MembershipRole = AccountCategories.ContractorPm,
        Status = "Active",
        CreatedAt = Now
    };

    private static Quotation DraftQuotation() => new()
    {
        Id = "qte_draft",
        TenderInvitationId = "tin_a",
        ProjectId = "prj_owned",
        OrgId = "org_a",
        SubmittedByUserId = "usr_pm",
        QuotationRefNo = "qref_draft",
        TotalBidMinorUnits = 2500,
        ProposedDurationMonths = 8,
        PaymentTermsText = "Monthly progress claims",
        ValidityDays = 14,
        Status = QuotationStatuses.Draft,
        CreatedAt = Now,
        UpdatedAt = Now,
        VersionNo = 1,
        ProposedStartDate = new DateOnly(2026, 12, 1),
        EstimatedCompletionDate = new DateOnly(2027, 8, 1),
        RowVersion = 1
    };

    private sealed class SequenceIds : IQuotationIdGenerator
    {
        private int count;

        public string NewQuotationId() => "qte_" + (++count).ToString("x32");

        public string NewLineId() => "qli_" + (++count).ToString("x32");

        public string NewQuotationRef() => "qref_" + (++count).ToString("x32");
    }

    private sealed class ThrowingIds : IQuotationIdGenerator
    {
        public string NewQuotationId() => throw new InvalidOperationException("Id allocated.");

        public string NewLineId() => throw new InvalidOperationException("Id allocated.");

        public string NewQuotationRef() => throw new InvalidOperationException("Id allocated.");
    }
}
