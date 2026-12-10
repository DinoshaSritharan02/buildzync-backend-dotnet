using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.Quotations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Quotations;

namespace BuildZync.Application.Tests;

public class QuotationApplicationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_draft_keeps_null_and_zero_apart_and_does_not_award_or_activate()
    {
        var invitation = Invite();
        var project = DraftProject();
        var store = new MemoryStore { Invitation = invitation };
        var service = Service(store);

        var created = await service.CreateAsync(Pm(), Input([Line("A", "0", null), Line("B", null, null)]), CancellationToken.None);

        Assert.Equal(0, created.Lines![0].AmountMinorUnits);
        Assert.Null(created.Lines[1].AmountMinorUnits);
        Assert.Equal(QuotationStatuses.Draft, created.Quotation!.Status);
        Assert.Equal("Accepted", invitation.Status);
        Assert.Null(invitation.SubmittedQuotationId);
        Assert.Equal("Draft", project.Status);
        Assert.Single(store.Quotations);
        Assert.Equal(2, store.Lines.Count);
    }

    [Fact]
    public async Task Submission_is_immutable_and_a_revision_does_not_change_the_submitted_line()
    {
        var store = new MemoryStore { Invitation = Invite() };
        var service = Service(store);
        var created = await service.CreateAsync(Pm(), Input([Line("A", "2500", null)]), CancellationToken.None);
        var submitted = await service.SubmitAsync(Pm(), created.Quotation!.Id, 1, null, CancellationToken.None);
        var edited = await service.ReplaceDraftAsync(Pm(), created.Quotation.Id, Input([Line("A", "9999", null)]), 2, CancellationToken.None);
        var revised = await service.ReviseAsync(Pm(), created.Quotation.Id, null, CancellationToken.None);
        await service.ReplaceDraftAsync(Pm(), revised.Quotation!.Id, Input([Line("A", "9999", null)]), 1, CancellationToken.None);

        Assert.Equal(QuotationStatuses.Submitted, submitted.Quotation!.Status);
        Assert.Equal(Now, submitted.Quotation.SubmittedAt);
        Assert.Equal(QuotationFailures.Immutable, edited.Failure);
        Assert.Null(edited.Lines);
        Assert.Equal(2500, store.Lines.Single(line => line.QuotationId == created.Quotation.Id).AmountMinorUnits);
        Assert.Equal(9999, store.Lines.Single(line => line.QuotationId == revised.Quotation.Id).AmountMinorUnits);
        Assert.Equal(QuotationStatuses.Submitted, store.Quotations.Single(quotation => quotation.Id == created.Quotation.Id).Status);
        Assert.Equal("Accepted", store.Invitation!.Status);
    }

    [Fact]
    public async Task A_concurrent_submit_and_a_failed_insert_do_not_publish_or_partially_save_another_quotation()
    {
        var existing = DraftQuotation();
        existing.TotalBidMinorUnits = 424242;
        var store = new MemoryStore { Invitation = Invite(), Quotations = [existing] };
        store.Lines.Add(new QuotationLineItem
        {
            Id = "qli_secret",
            QuotationId = existing.Id,
            ItemCode = "A",
            Description = "Secret concrete",
            Unit = "m3",
            Quantity = 1,
            AmountMinorUnits = 424242,
            SortOrder = 0
        });
        var service = Service(store);
        store.BeforeSubmit = () => existing.Status = QuotationStatuses.Submitted;
        var raced = await service.SubmitAsync(Pm(), existing.Id, 1, null, CancellationToken.None);
        store.InsertResult = QuotationPersistenceResult.NotStored;
        var collided = await service.ReviseAsync(Pm(), existing.Id, null, CancellationToken.None);

        Assert.Equal(QuotationFailures.StaleVersion, raced.Failure);
        Assert.Null(raced.Quotation);
        Assert.Equal(QuotationStatuses.Submitted, existing.Status);
        Assert.Equal(QuotationFailures.IdConflict, collided.Failure);
        Assert.Null(collided.Lines);
        Assert.DoesNotContain("424242", collided.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret concrete", collided.Message, StringComparison.Ordinal);
        Assert.Single(store.Quotations);
        Assert.Single(store.Lines);
    }

    [Fact]
    public async Task Cross_tenant_unauthenticated_and_wrong_role_calls_return_no_prices()
    {
        var quotation = DraftQuotation();
        var store = new MemoryStore
        {
            Invitation = Invite(),
            Quotations = [quotation],
            Memberships = [Member("usr_other", "org_b")]
        };
        store.Lines.Add(new QuotationLineItem
        {
            Id = "qli_secret",
            QuotationId = quotation.Id,
            ItemCode = "A",
            Description = "Secret concrete",
            Unit = "m3",
            Quantity = 1,
            AmountMinorUnits = 424242,
            SortOrder = 0
        });
        var service = Service(store);

        var other = await service.ReadAsync(Pm("usr_other"), quotation.Id, CancellationToken.None);
        var anonymous = await service.CreateAsync(null, Input([Line("A", "10", null)]), CancellationToken.None);
        var owner = await service.CreateAsync(new ActorContext { UserId = "usr_owner", Role = ActorRole.Owner }, Input([Line("A", "10", null)]), CancellationToken.None);
        var history = await service.ListOwnAsync(Pm("usr_other"), "tin_a", CancellationToken.None);

        Assert.Equal(QuotationFailures.NotFound, other.Failure);
        Assert.Null(other.Lines);
        Assert.Equal(QuotationFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(QuotationFailures.WrongRole, owner.Failure);
        Assert.Equal(QuotationFailures.NotFound, history.Failure);
        Assert.Null(history.History);
        Assert.DoesNotContain("Secret concrete", other.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("424242", history.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_different_active_pm_submit_stores_the_submitting_actor()
    {
        var store = new MemoryStore
        {
            Invitation = Invite(),
            Memberships = [Member("usr_pm", "org_a"), Member("usr_pm_sender", "org_a")]
        };
        var service = Service(store);
        var created = await service.CreateAsync(Pm(), Input([Line("A", "2500", null)]), CancellationToken.None);
        Assert.Equal("usr_pm", created.Quotation!.SubmittedByUserId);

        var submitted = await service.SubmitAsync(Pm("usr_pm_sender"), created.Quotation.Id, 1, null, CancellationToken.None);

        Assert.Equal("usr_pm_sender", submitted.Quotation!.SubmittedByUserId);
        Assert.Equal("usr_pm_sender", store.Quotations.Single().SubmittedByUserId);
        Assert.Equal("Accepted", store.Invitation!.Status);
        Assert.Null(store.Invitation.SubmittedQuotationId);
    }

    private static QuotationApplicationService Service(MemoryStore store) =>
        new(store, new SequenceIds(), new FixedClock(Now));

    private static ActorContext Pm(string userId = "usr_pm") =>
        new() { UserId = userId, Role = ActorRole.ContractorPm, OrganisationId = "org_client" };

    private static QuotationDraftInput Input(IReadOnlyList<QuotationLineInput> lines) =>
        new("tin_a", null, null, 8, "Monthly progress claims", 14, new DateOnly(2026, 12, 1), new DateOnly(2027, 8, 1), lines);

    private static QuotationLineInput Line(string code, string? amount, string? rate) =>
        new(code, "Secret concrete", "m3", "1", rate, amount, false, 0);

    private static TenderInvitation Invite() => new()
    {
        Id = "tin_a",
        ProjectId = "prj_owned",
        OrgId = "org_a",
        InvitedByUserId = "usr_owner",
        TenderTitle = "Secret title",
        TenderRefNo = "tnd_a",
        Status = "Accepted",
        SubmissionDeadline = new DateOnly(2026, 12, 15),
        CreatedAt = Now,
        UpdatedAt = Now,
        TenderRoundId = "rnd_a"
    };

    private static Project DraftProject() => new()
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

    private static OrganisationMembership Member(string userId, string orgId) => new()
    {
        Id = "mem_" + orgId + userId,
        OrgId = orgId,
        UserId = userId,
        MembershipRole = "ContractorPM",
        Status = "Active",
        CreatedAt = Now
    };

    private sealed class MemoryStore : IQuotationStore
    {
        public TenderInvitation? Invitation { get; set; }

        public List<Quotation> Quotations { get; set; } = [];

        public List<QuotationLineItem> Lines { get; } = [];

        public List<OrganisationMembership> Memberships { get; set; } = [Member("usr_pm", "org_a")];

        public QuotationPersistenceResult InsertResult { get; set; } = QuotationPersistenceResult.Stored;

        public Action? BeforeSubmit { get; set; }

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult(Invitation?.Id == invitationId ? Invitation : null);

        public Task<IReadOnlyList<OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<OrganisationMembership>>(Memberships.Where(membership => membership.UserId == userId).ToArray());

        public Task<IReadOnlyList<Quotation>> ListForInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Quotation>>(Quotations.Where(quotation => quotation.TenderInvitationId == invitationId).ToArray());

        public Task<Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult(Quotations.FirstOrDefault(quotation => quotation.Id == quotationId));

        public Task<IReadOnlyList<QuotationLineItem>> ListLinesAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<QuotationLineItem>>(Lines.Where(line => line.QuotationId == quotationId).ToArray());

        public Task<QuotationPersistenceResult> InsertAsync(
            Quotation quotation,
            IReadOnlyList<QuotationLineItem> lines,
            CancellationToken cancellationToken)
        {
            if (InsertResult != QuotationPersistenceResult.Stored
                || Quotations.Any(existing => existing.Id == quotation.Id || existing.VersionNo == quotation.VersionNo && existing.TenderInvitationId == quotation.TenderInvitationId))
            {
                return Task.FromResult(QuotationPersistenceResult.NotStored);
            }

            Quotations.Add(quotation);
            Lines.AddRange(lines);
            return Task.FromResult(QuotationPersistenceResult.Stored);
        }

        public Task<bool> ReplaceDraftAsync(
            Quotation quotation,
            IReadOnlyList<QuotationLineItem> lines,
            long expectedRowVersion,
            CancellationToken cancellationToken)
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
            return Task.FromResult(true);
        }

        public Task<bool> SubmitAsync(
            string quotationId,
            long expectedRowVersion,
            DateTimeOffset submittedAt,
            string submittedByUserId,
            CancellationToken cancellationToken)
        {
            BeforeSubmit?.Invoke();
            BeforeSubmit = null;
            var current = Quotations.FirstOrDefault(existing => existing.Id == quotationId);
            if (current is null || current.Status != QuotationStatuses.Draft || current.RowVersion != expectedRowVersion)
            {
                return Task.FromResult(false);
            }

            current.Status = QuotationStatuses.Submitted;
            current.SubmittedAt = submittedAt;
            current.SubmittedByUserId = submittedByUserId;
            current.RowVersion = expectedRowVersion + 1;
            return Task.FromResult(true);
        }
    }

    private sealed class SequenceIds : IQuotationIdGenerator
    {
        private int count;

        public string NewQuotationId() => "qte_" + (++count).ToString("x32");

        public string NewLineId() => "qli_" + (++count).ToString("x32");

        public string NewQuotationRef() => "qref_" + (++count).ToString("x32");
    }

    private sealed class FixedClock(DateTimeOffset now) : IInvitationClock
    {
        public DateTimeOffset UtcNow => now;
    }
}
