using System.Data;
using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.Quotations;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Domain.Modules.Tender.Quotations;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.OwnerDrafts;
using BuildZync.Infrastructure.Persistence.OwnerQuoteComparison;
using BuildZync.Infrastructure.Persistence.PrivateInvitations;
using BuildZync.Infrastructure.Persistence.Quotations;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Real EF Core acceptance for the M2 tender workflow.
/// Every fact stays NOT_RUN until <see cref="M2PostgresAcceptanceGate.AuthorizedDatabaseName"/> is set.
/// The bodies do not create, drop, or migrate a database.
/// </summary>
public sealed class M2PostgresAcceptanceTests
{
    [M2PostgresFact]
    public async Task Draft_persists_the_canonical_id_and_rejects_a_foreign_owner()
    {
        await using var session = await M2PostgresSession.OpenAsync();
        var owner = await session.AddUserAsync(AccountCategories.ProjectOwner);
        var other = await session.AddUserAsync(AccountCategories.ProjectOwner);
        await session.Db.SaveChangesAsync();

        var drafts = session.Drafts();
        var created = await drafts.CreateAsync(Owner(owner), DraftInput(), DateTimeOffset.UtcNow, CancellationToken.None);
        Assert.True(created.Succeeded);
        var project = created.Project!;
        session.NoteProject(project.Id);
        Assert.StartsWith("prj_", project.Id, StringComparison.Ordinal);
        Assert.Null(project.BaselineBudgetMinorUnits);

        await using var reader = await session.BranchAsync();
        var stored = await reader.Drafts().ReadAsync(Owner(owner), project.Id, CancellationToken.None);
        Assert.Equal(project.Id, stored.Project!.Id);
        Assert.Equal(project.ProjectCode, stored.Project.ProjectCode);

        var foreign = await reader.Drafts().ReadAsync(Owner(other), project.Id, CancellationToken.None);
        Assert.False(foreign.Succeeded);
        Assert.Equal(DraftFailures.NotOwner, foreign.Failure);
        Assert.Null(foreign.Project);

        var sameVersion = project.RowVersion;
        var otherEdit = reader.Drafts().EditAsync(Owner(owner), project.Id, EditInput("Other"), sameVersion, DateTimeOffset.UtcNow, CancellationToken.None);
        var keptEdit = session.Drafts().EditAsync(Owner(owner), project.Id, EditInput("Kept"), sameVersion, DateTimeOffset.UtcNow, CancellationToken.None);
        await Task.WhenAll(otherEdit, keptEdit);
        var edits = new[] { otherEdit.Result, keptEdit.Result };
        Assert.Equal(1, edits.Count(edit => edit.Succeeded));
        Assert.Contains(edits, edit => edit.Failure == DraftFailures.StaleVersion);
        var after = await session.Db.Projects.AsNoTracking().SingleAsync(row => row.Id == project.Id);
        Assert.Contains(after.Title, new[] { "Kept", "Other" });
        Assert.Equal(sameVersion + 1, after.RowVersion);
        session.Db.ChangeTracker.Clear();

        var token = Guid.NewGuid().ToString("N");
        await using var rollback = await session.Db.Database.BeginTransactionAsync();
        session.Db.Projects.Add(CopyProject(after, token + "a", token));
        session.Db.Projects.Add(CopyProject(after, token + "b", token));
        await Assert.ThrowsAsync<DbUpdateException>(() => session.Db.SaveChangesAsync());
        await rollback.RollbackAsync();
        session.Db.ChangeTracker.Clear();
        Assert.Equal(0, await session.Db.Projects.CountAsync(row => row.ProjectCode == token));
    }

    [M2PostgresFact]
    public async Task Invitations_persist_direct_and_competitive_rounds_and_isolate_firms()
    {
        await using var session = await M2PostgresSession.OpenAsync();
        var owner = await session.AddUserAsync(AccountCategories.ProjectOwner);
        var firms = new List<Organisation>();
        var firmUsers = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            var userId = await session.AddUserAsync(AccountCategories.ContractorPm);
            firmUsers.Add(userId);
            firms.Add(await session.AddOrganisationAsync(userId));
        }

        var fourth = await session.AddOrganisationAsync(await session.AddUserAsync(AccountCategories.ContractorPm));
        var expired = await session.AddOrganisationAsync(await session.AddUserAsync(AccountCategories.ContractorPm));
        expired.VerificationExpiresAt = session.AcceptanceDate.AddDays(-1);
        var boundary = await session.AddOrganisationAsync(await session.AddUserAsync(AccountCategories.ContractorPm));
        var revokedUser = await session.AddUserAsync(AccountCategories.ContractorPm);
        var revokedFirm = await session.AddOrganisationAsync(revokedUser);
        var outsider = await session.AddUserAsync(AccountCategories.ContractorPm);
        var outsideFirm = await session.AddOrganisationAsync(outsider);
        await session.AddMembershipAsync(firmUsers[0], firms[0].Id);
        await session.AddMembershipAsync(revokedUser, revokedFirm.Id);
        await session.Db.SaveChangesAsync();
        var project = await session.CreateDraftAsync(owner);
        var district = session.RunToken + Guid.NewGuid().ToString("N");
        var category = session.RunToken + "cat";
        foreach (var firm in firms.Append(expired))
        {
            firm.ServiceDistricts = [district];
            firm.ServiceCategories = [category];
        }

        await session.Db.SaveChangesAsync();

        var direct = await session.Invitations().IssueAsync(Owner(owner), Issue(project, InvitationKinds.DirectQuotation, [firms[0].Id]), CancellationToken.None);
        Assert.True(direct.Succeeded);
        session.Track(direct);
        Assert.Single(direct.Invitations!);
        var ownInvitation = await session.Invitations().ReadOwnAsync(Contractor(firmUsers[0]), direct.Invitations![0].Id, CancellationToken.None);
        Assert.Equal(direct.Invitations[0].Id, Assert.Single(ownInvitation.Invitations!).Id);
        var foreignInvitation = await session.Invitations().ReadOwnAsync(Contractor(outsider), direct.Invitations[0].Id, CancellationToken.None);
        Assert.Equal(InvitationFailures.NotFound, foreignInvitation.Failure);
        var ownList = await session.Invitations().ListOwnAsync(Contractor(firmUsers[0]), CancellationToken.None);
        Assert.Contains(ownList.Invitations!, invitation => invitation.Id == direct.Invitations[0].Id);

        var duplicate = await session.Invitations().IssueAsync(Owner(owner), Issue(project, InvitationKinds.DirectQuotation, [firms[0].Id]), CancellationToken.None);
        Assert.Equal(InvitationFailures.DuplicateFirm, duplicate.Failure);

        var two = await session.CreateDraftAsync(owner);
        var twoRound = await session.Invitations().IssueAsync(Owner(owner), Issue(two, InvitationKinds.Competitive, [firms[0].Id, firms[1].Id]), CancellationToken.None);
        Assert.True(twoRound.Succeeded);
        session.Track(twoRound);
        Assert.Equal(2, twoRound.Invitations!.Count);

        var three = await session.CreateDraftAsync(owner);
        var threeRound = await session.Invitations().IssueAsync(Owner(owner), Issue(three, InvitationKinds.Competitive, [firms[0].Id, firms[1].Id, firms[2].Id]), CancellationToken.None);
        Assert.True(threeRound.Succeeded);
        session.Track(threeRound);
        Assert.Equal(3, threeRound.Invitations!.Count);

        var expiredProject = await session.CreateDraftAsync(owner);
        var expiredIssue = await session.Invitations().IssueAsync(Owner(owner), Issue(expiredProject, InvitationKinds.DirectQuotation, [expired.Id]), CancellationToken.None);
        Assert.Equal(InvitationFailures.FirmIneligible, expiredIssue.Failure);

        var cards = await session.Invitations().SearchDirectoryAsync(new ContractorDirectoryFilter(district, null, category), CancellationToken.None);
        var returned = cards.Directory!.Select(card => card.OrganisationId).Order(StringComparer.Ordinal).ToArray();
        var eligible = firms.Select(firm => firm.Id).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(eligible, returned);
        Assert.All(returned, id => Assert.Contains(eligible, eligibleId => eligibleId == id));
        Assert.DoesNotContain(returned, id => id == expired.Id);
        Assert.DoesNotContain(returned, id => id == fourth.Id || id == revokedFirm.Id || id == outsideFirm.Id || id == boundary.Id);

        var raceProject = await session.CreateDraftAsync(owner);
        await using var contender = await session.BranchAsync();
        var left = session.Invitations().IssueAsync(Owner(owner), Issue(raceProject, InvitationKinds.DirectQuotation, [firms[2].Id]), CancellationToken.None);
        var right = contender.Invitations().IssueAsync(Owner(owner), Issue(raceProject, InvitationKinds.DirectQuotation, [firms[2].Id]), CancellationToken.None);
        await Task.WhenAll(left, right);
        var outcomes = new[] { left.Result, right.Result };
        Assert.Equal(1, outcomes.Count(outcome => outcome.Succeeded));
        Assert.Contains(outcomes, outcome => outcome.Failure == InvitationFailures.DuplicateFirm);
        if (left.Result.Succeeded)
        {
            session.Track(left.Result);
        }

        if (right.Result.Succeeded)
        {
            session.Track(right.Result);
        }

        Assert.Equal(1, await session.Db.Set<TenderInvitation>().CountAsync(row => row.ProjectId == raceProject && row.OrgId == firms[2].Id));

        await session.AddMembershipAsync(outsider, outsideFirm.Id);
        await session.Db.SaveChangesAsync();
        var visible = await session.Invitations().ListOwnAsync(Contractor(outsider), CancellationToken.None);
        Assert.DoesNotContain(visible.Invitations ?? [], invitation => invitation.OrgId == firms[0].Id);
        var stillHidden = await session.Invitations().ReadOwnAsync(Contractor(outsider), direct.Invitations![0].Id, CancellationToken.None);
        Assert.Equal(InvitationFailures.NotFound, stillHidden.Failure);

        var fourProject = await session.CreateDraftAsync(owner);
        var four = await session.Invitations().IssueAsync(
            Owner(owner),
            Issue(fourProject, InvitationKinds.Competitive, [firms[0].Id, firms[1].Id, firms[2].Id, fourth.Id]),
            CancellationToken.None);
        Assert.Equal(InvitationFailures.FirmCountRejected, four.Failure);
        Assert.Equal(0, await session.Db.Set<TenderInvitation>().CountAsync(row => row.ProjectId == fourProject));
        Assert.Equal(0, await session.Db.Set<TenderRound>().CountAsync(row => row.ProjectId == fourProject));

        boundary.VerificationExpiresAt = session.AcceptanceDate;
        await session.Db.SaveChangesAsync();
        var boundaryProject = await session.CreateDraftAsync(owner);
        var boundaryIssue = await session.Invitations().IssueAsync(
            Owner(owner),
            Issue(boundaryProject, InvitationKinds.DirectQuotation, [boundary.Id]),
            CancellationToken.None);
        Assert.True(boundaryIssue.Succeeded);
        session.Track(boundaryIssue);

        var revokedProject = await session.CreateDraftAsync(owner);
        var revokedIssue = await session.Invitations().IssueAsync(
            Owner(owner),
            Issue(revokedProject, InvitationKinds.DirectQuotation, [revokedFirm.Id]),
            CancellationToken.None);
        Assert.True(revokedIssue.Succeeded);
        session.Track(revokedIssue);
        var revokedInvitationId = revokedIssue.Invitations![0].Id;
        var beforeRevoke = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == revokedInvitationId);
        var membership = await session.Db.Set<OrganisationMembership>().SingleAsync(row => row.UserId == revokedUser && row.OrgId == revokedFirm.Id);
        membership.RevokedAt = DateTimeOffset.UtcNow;
        await session.Db.SaveChangesAsync();
        await AssertInvitationHiddenAndUnchangedAsync(session, revokedUser, revokedInvitationId, beforeRevoke);

        membership.RevokedAt = null;
        membership.Status = "Inactive";
        await session.Db.SaveChangesAsync();
        await AssertInvitationHiddenAndUnchangedAsync(session, revokedUser, revokedInvitationId, beforeRevoke);
    }

    [M2PostgresFact]
    public async Task One_invitation_response_wins_and_the_loser_changes_nothing()
    {
        await using var session = await M2PostgresSession.OpenAsync();
        var owner = await session.AddUserAsync(AccountCategories.ProjectOwner);
        var member = await session.AddUserAsync(AccountCategories.ContractorPm);
        var stranger = await session.AddUserAsync(AccountCategories.ContractorPm);
        var firm = await session.AddOrganisationAsync(member);
        await session.AddMembershipAsync(member, firm.Id);
        var strangerFirm = await session.AddOrganisationAsync(stranger);
        await session.AddMembershipAsync(stranger, strangerFirm.Id);
        await session.Db.SaveChangesAsync();
        var project = await session.CreateDraftAsync(owner);
        var issued = await session.Invitations().IssueAsync(Owner(owner), Issue(project, InvitationKinds.DirectQuotation, [firm.Id]), CancellationToken.None);
        Assert.True(issued.Succeeded);
        session.Track(issued);
        var invitation = issued.Invitations![0];

        var denied = await session.Invitations().RespondAsync(
            Contractor(stranger),
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null),
            CancellationToken.None);
        Assert.Equal(InvitationFailures.NotFound, denied.Failure);
        var unchanged = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitation.Id);
        Assert.Equal(InvitationStatuses.Invited, unchanged.Status);
        var blank = await session.Invitations().RespondAsync(
            Contractor(member),
            new InvitationResponseInput(invitation.Id, InvitationDecisions.Decline, "   ", null),
            CancellationToken.None);
        Assert.Equal(InvitationFailures.InvalidMetadata, blank.Failure);
        var still = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitation.Id);
        Assert.Equal(unchanged.Status, still.Status);
        Assert.Equal(unchanged.AcceptedAt, still.AcceptedAt);
        Assert.Equal(unchanged.DeclinedReason, still.DeclinedReason);
        Assert.Equal(unchanged.SubmittedQuotationId, still.SubmittedQuotationId);
        Assert.Equal(unchanged.UpdatedAt, still.UpdatedAt);

        await using var contender = await session.BranchAsync();
        var accept = session.Invitations().RespondAsync(Contractor(member), new InvitationResponseInput(invitation.Id, InvitationDecisions.Accept, null, null), CancellationToken.None);
        var decline = contender.Invitations().RespondAsync(Contractor(member), new InvitationResponseInput(invitation.Id, InvitationDecisions.Decline, "Capacity is full", null), CancellationToken.None);
        await Task.WhenAll(accept, decline);
        var results = new[] { accept.Result, decline.Result };
        Assert.Equal(1, results.Count(result => result.Succeeded));
        Assert.Contains(results, result => result.Failure == InvitationFailures.StaleResponse);
        var stored = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitation.Id);
        Assert.Null(stored.SubmittedQuotationId);
        if (stored.Status == "Accepted")
        {
            Assert.NotNull(stored.AcceptedAt);
            Assert.Null(stored.DeclinedReason);
        }
        else
        {
            Assert.Equal("Declined", stored.Status);
            Assert.Null(stored.AcceptedAt);
            Assert.Equal("Capacity is full", stored.DeclinedReason);
        }
    }

    [M2PostgresFact]
    public async Task Quotations_keep_null_distinct_from_zero_and_roll_back_a_failed_insert()
    {
        await using var session = await M2PostgresSession.OpenAsync();
        var owner = await session.AddUserAsync(AccountCategories.ProjectOwner);
        var author = await session.AddUserAsync(AccountCategories.ContractorPm);
        var submitter = await session.AddUserAsync(AccountCategories.ContractorPm);
        var firm = await session.AddOrganisationAsync(author);
        await session.AddMembershipAsync(author, firm.Id);
        await session.AddMembershipAsync(submitter, firm.Id);
        await session.Db.SaveChangesAsync();
        var project = await session.CreateDraftAsync(owner);
        var issued = await session.Invitations().IssueAsync(Owner(owner), Issue(project, InvitationKinds.DirectQuotation, [firm.Id]), CancellationToken.None);
        session.Track(issued);
        var invitationId = issued.Invitations![0].Id;
        await session.Invitations().RespondAsync(Contractor(author), new InvitationResponseInput(invitationId, InvitationDecisions.Accept, null, null), CancellationToken.None);

        var created = await session.Quotations().CreateAsync(Contractor(author), Quote(invitationId, "0"), CancellationToken.None);
        Assert.True(created.Succeeded);
        session.NoteQuotation(created.Quotation!.Id);
        var lines = await session.Db.Set<QuotationLineItem>().AsNoTracking().Where(line => line.QuotationId == created.Quotation.Id).ToListAsync();
        Assert.Contains(lines, line => line.AmountMinorUnits is null);
        Assert.Contains(lines, line => line.AmountMinorUnits == 0);
        Assert.Equal(0L, created.Quotation.TotalBidMinorUnits);
        var pricedHeader = await session.Db.Set<Quotation>().AsNoTracking().SingleAsync(row => row.Id == created.Quotation.Id);
        Assert.Equal(0L, pricedHeader.TotalBidMinorUnits);

        var submitted = await session.Quotations().SubmitAsync(Contractor(submitter), created.Quotation.Id, created.Quotation.RowVersion, null, CancellationToken.None);
        Assert.True(submitted.Succeeded);
        var stored = await session.Db.Set<Quotation>().AsNoTracking().SingleAsync(row => row.Id == created.Quotation.Id);
        Assert.Equal(QuotationStatuses.Submitted, stored.Status);
        Assert.Equal(submitter, stored.SubmittedByUserId);
        var immutable = await session.Quotations().ReplaceDraftAsync(Contractor(author), stored.Id, Quote(invitationId, "0"), stored.RowVersion, CancellationToken.None);
        Assert.Equal(QuotationFailures.Immutable, immutable.Failure);
        Assert.Equal(stored.TotalBidMinorUnits, (await session.Db.Set<Quotation>().AsNoTracking().SingleAsync(row => row.Id == stored.Id)).TotalBidMinorUnits);

        await using var contender = await session.BranchAsync();
        var left = session.Quotations().ReviseAsync(Contractor(author), stored.Id, null, CancellationToken.None);
        var right = contender.Quotations().ReviseAsync(Contractor(submitter), stored.Id, null, CancellationToken.None);
        await Task.WhenAll(left, right);
        var revisions = new[] { left.Result, right.Result };
        Assert.Equal(1, revisions.Count(result => result.Succeeded));
        var winner = revisions.Single(result => result.Succeeded).Quotation!;
        session.NoteQuotation(winner.Id);
        Assert.Equal(2, winner.VersionNo);
        Assert.Equal(QuotationStatuses.Draft, winner.Status);
        Assert.Equal(QuotationStatuses.Submitted, (await session.Db.Set<Quotation>().AsNoTracking().SingleAsync(row => row.Id == stored.Id)).Status);
        var stale = await session.Quotations().ReplaceDraftAsync(Contractor(author), winner.Id, Quote(invitationId, "0"), 99, CancellationToken.None);
        Assert.Equal(QuotationFailures.StaleVersion, stale.Failure);

        var quotationsBeforeReject = await session.Db.Set<Quotation>().CountAsync(row => row.TenderInvitationId == invitationId);
        var rejected = await session.Quotations().ReplaceDraftAsync(Contractor(author), winner.Id, Quote(invitationId, "-1"), winner.RowVersion, CancellationToken.None);
        Assert.Equal(QuotationFailures.InvalidMoney, rejected.Failure);
        Assert.Equal(quotationsBeforeReject, await session.Db.Set<Quotation>().CountAsync(row => row.TenderInvitationId == invitationId));

        var submittedV2 = await session.Quotations().SubmitAsync(Contractor(submitter), winner.Id, winner.RowVersion, null, CancellationToken.None);
        Assert.True(submittedV2.Succeeded);

        var projectBeforeReject = await session.Db.Projects.AsNoTracking().SingleAsync(row => row.Id == project);
        var invitationBeforeReject = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitationId);
        var failedId = "qte_m2pg_" + Guid.NewGuid().ToString("N");
        var store = new EfQuotationStore(session.Db);
        var failed = await Record.ExceptionAsync(() => store.InsertAsync(new Quotation
        {
            Id = failedId,
            TenderInvitationId = invitationId,
            ProjectId = project,
            OrgId = firm.Id,
            SubmittedByUserId = author,
            QuotationRefNo = "qref_m2pg_" + Guid.NewGuid().ToString("N"),
            TotalBidMinorUnits = -1,
            ProposedDurationMonths = 3,
            PaymentTermsText = "Milestone",
            Status = QuotationStatuses.Draft,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow,
            VersionNo = 9,
            ProposedStartDate = new DateOnly(2026, 12, 1),
            EstimatedCompletionDate = new DateOnly(2027, 3, 1)
        },
        [
            new QuotationLineItem
            {
                Id = "qli_m2pg_" + Guid.NewGuid().ToString("N"),
                QuotationId = failedId,
                ItemCode = "NEG",
                Description = "Rejected",
                Unit = "item",
                Quantity = 1m,
                AmountMinorUnits = -1
            }
        ], CancellationToken.None));
        Assert.NotNull(failed);
        Assert.False(await session.Db.Set<Quotation>().AnyAsync(row => row.Id == failedId));
        Assert.False(await session.Db.Set<QuotationLineItem>().AnyAsync(line => line.QuotationId == failedId));
        var projectAfterReject = await session.Db.Projects.AsNoTracking().SingleAsync(row => row.Id == project);
        var invitationAfterReject = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitationId);
        Assert.Equal(projectBeforeReject.RowVersion, projectAfterReject.RowVersion);
        Assert.Equal(projectBeforeReject.Status, projectAfterReject.Status);
        Assert.Equal(invitationBeforeReject.Status, invitationAfterReject.Status);
        Assert.Equal(invitationBeforeReject.SubmittedQuotationId, invitationAfterReject.SubmittedQuotationId);
        Assert.Equal(quotationsBeforeReject, await session.Db.Set<Quotation>().CountAsync(row => row.TenderInvitationId == invitationId));
    }

    [M2PostgresFact]
    public async Task Comparison_reads_the_latest_submitted_version_and_writes_nothing()
    {
        await using var session = await M2PostgresSession.OpenAsync();
        var owner = await session.AddUserAsync(AccountCategories.ProjectOwner);
        var other = await session.AddUserAsync(AccountCategories.ProjectOwner);
        var pm = await session.AddUserAsync(AccountCategories.ContractorPm);
        var firm = await session.AddOrganisationAsync(pm);
        await session.AddMembershipAsync(pm, firm.Id);
        await session.Db.SaveChangesAsync();
        var project = await session.CreateDraftAsync(owner);
        var issued = await session.Invitations().IssueAsync(Owner(owner), Issue(project, InvitationKinds.DirectQuotation, [firm.Id]), CancellationToken.None);
        session.Track(issued);
        var invitationId = issued.Invitations![0].Id;
        var created = await session.Quotations().CreateAsync(Contractor(pm), Quote(invitationId, null), CancellationToken.None);
        session.NoteQuotation(created.Quotation!.Id);
        await session.Quotations().SubmitAsync(Contractor(pm), created.Quotation.Id, created.Quotation.RowVersion, null, CancellationToken.None);
        var revised = await session.Quotations().ReviseAsync(Contractor(pm), created.Quotation.Id, null, CancellationToken.None);
        session.NoteQuotation(revised.Quotation!.Id);
        var before = await session.Db.Set<Quotation>().AsNoTracking().CountAsync();
        var projectBefore = await session.Db.Projects.AsNoTracking().SingleAsync(row => row.Id == project);
        var roundBefore = await session.Db.Set<TenderRound>().AsNoTracking().SingleAsync(row => row.Id == issued.Round!.Id);
        var invitationBefore = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitationId);
        var submittedBefore = await session.Db.Set<Quotation>().AsNoTracking().SingleAsync(row => row.Id == created.Quotation.Id);
        var linesBefore = await session.Db.Set<QuotationLineItem>().AsNoTracking()
            .Where(line => line.QuotationId == created.Quotation.Id)
            .OrderBy(line => line.SortOrder)
            .ToListAsync();
        Assert.Equal(0L, submittedBefore.TotalBidMinorUnits);
        Assert.All(linesBefore, line => Assert.Null(line.AmountMinorUnits));
        session.Db.ChangeTracker.Clear();

        var compared = await session.Comparison().CompareAsync(Owner(owner), project, null, CancellationToken.None);
        var bid = Assert.Single(compared.Bids!);
        Assert.True(bid.SelectionReady);
        Assert.Equal(created.Quotation.Id, bid.QuotationId);
        Assert.NotEqual(revised.Quotation.Id, bid.QuotationId);
        Assert.Contains(bid.Lines, line => line.AmountMinorUnits is null);
        var detail = await session.Comparison().ReadSubmittedAsync(Owner(owner), created.Quotation.Id, null, CancellationToken.None);
        Assert.Equal(created.Quotation.Id, detail.Detail!.QuotationId);
        var hiddenDraft = await session.Comparison().ReadSubmittedAsync(Owner(owner), revised.Quotation.Id, null, CancellationToken.None);
        Assert.Equal(ComparisonFailures.NotFound, hiddenDraft.Failure);
        var foreign = await session.Comparison().CompareAsync(Owner(other), project, null, CancellationToken.None);
        Assert.Equal(ComparisonFailures.NotOwner, foreign.Failure);
        Assert.Null(foreign.Bids);
        Assert.False(session.Db.ChangeTracker.HasChanges());
        Assert.Equal(before, await session.Db.Set<Quotation>().AsNoTracking().CountAsync());
        var projectAfter = await session.Db.Projects.AsNoTracking().SingleAsync(row => row.Id == project);
        var roundAfter = await session.Db.Set<TenderRound>().AsNoTracking().SingleAsync(row => row.Id == issued.Round!.Id);
        var invitationAfter = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitationId);
        var submittedAfter = await session.Db.Set<Quotation>().AsNoTracking().SingleAsync(row => row.Id == created.Quotation.Id);
        var linesAfter = await session.Db.Set<QuotationLineItem>().AsNoTracking()
            .Where(line => line.QuotationId == created.Quotation.Id)
            .OrderBy(line => line.SortOrder)
            .ToListAsync();
        Assert.Equal(projectBefore.RowVersion, projectAfter.RowVersion);
        Assert.Equal(projectBefore.Status, projectAfter.Status);
        Assert.Equal(roundBefore.Status, roundAfter.Status);
        Assert.Equal(invitationBefore.Status, invitationAfter.Status);
        Assert.Equal(submittedBefore.Status, submittedAfter.Status);
        Assert.Equal(submittedBefore.RowVersion, submittedAfter.RowVersion);
        Assert.Equal(submittedBefore.TotalBidMinorUnits, submittedAfter.TotalBidMinorUnits);
        Assert.Equal(linesBefore.Select(line => line.AmountMinorUnits), linesAfter.Select(line => line.AmountMinorUnits));
        Assert.Equal(linesBefore.Select(line => line.Quantity), linesAfter.Select(line => line.Quantity));
    }

    private static async Task AssertInvitationHiddenAndUnchangedAsync(
        M2PostgresSession session,
        string userId,
        string invitationId,
        TenderInvitation before)
    {
        var deniedRead = await session.Invitations().ReadOwnAsync(Contractor(userId), invitationId, CancellationToken.None);
        Assert.Equal(InvitationFailures.NotFound, deniedRead.Failure);
        var deniedList = await session.Invitations().ListOwnAsync(Contractor(userId), CancellationToken.None);
        Assert.DoesNotContain(deniedList.Invitations ?? [], invitation => invitation.Id == invitationId);
        var deniedResponse = await session.Invitations().RespondAsync(
            Contractor(userId),
            new InvitationResponseInput(invitationId, InvitationDecisions.Accept, null, null),
            CancellationToken.None);
        Assert.Equal(InvitationFailures.NotFound, deniedResponse.Failure);
        var after = await session.Db.Set<TenderInvitation>().AsNoTracking().SingleAsync(row => row.Id == invitationId);
        Assert.Equal(before.Status, after.Status);
        Assert.Equal(before.AcceptedAt, after.AcceptedAt);
        Assert.Equal(before.DeclinedReason, after.DeclinedReason);
        Assert.Equal(before.SubmittedQuotationId, after.SubmittedQuotationId);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
    }

    private static ActorContext Owner(string userId) => new() { UserId = userId, Role = ActorRole.Owner };

    private static ActorContext Contractor(string userId) => new() { UserId = userId, Role = ActorRole.ContractorPm };

    private static DraftCreateInput DraftInput(string title = "House") =>
        new(title, "Colombo", "Borella", "Residential", null, null);

    private static DraftEditInput EditInput(string title) =>
        new(title, "Colombo", "Borella", "Residential", null, null);

    private static InvitationIssueInput Issue(string projectId, string kind, IReadOnlyList<string> firms) =>
        new(projectId, kind, firms, new DateOnly(2026, 12, 15), null, null);

    private static QuotationDraftInput Quote(string invitationId, string? pricedAmount) =>
        new(
            invitationId,
            null,
            null,
            3,
            "Milestone",
            14,
            new DateOnly(2026, 12, 1),
            new DateOnly(2027, 3, 1),
            [
                new QuotationLineInput("A", "Concrete", "m3", "1.00", null, null, false, 0),
                new QuotationLineInput("B", "Zero", "item", "1.00", null, pricedAmount, false, 1)
            ]);

    private static Project CopyProject(Project source, string id, string projectCode) => new()
    {
        Id = id,
        OwnerUserId = source.OwnerUserId,
        Title = source.Title,
        ProjectCode = projectCode,
        ProjectType = source.ProjectType,
        Location = source.Location,
        District = source.District,
        Status = source.Status,
        CreatedAt = source.CreatedAt,
        UpdatedAt = source.UpdatedAt,
        RowVersion = 1
    };
}

/// <summary>
/// One acceptance connection. Child sessions share the run ledger and do not delete rows.
/// Only the root session cleans up, and only rows inside this run's namespace.
/// Cleanup has not been executed against PostgreSQL. A crash after commit can leave rows
/// until the operator runs the manifest recovery on the authorized disposable database.
/// Dispose never drops a database.
/// </summary>
internal sealed class M2PostgresSession : IAsyncDisposable
{
    private readonly string connectionString;
    private readonly M2AcceptanceLedger ledger;
    private readonly bool ownsCleanup;

    private M2PostgresSession(BuildZyncDbContext db, string connectionString, M2AcceptanceLedger ledger, bool ownsCleanup)
    {
        Db = db;
        this.connectionString = connectionString;
        this.ledger = ledger;
        this.ownsCleanup = ownsCleanup;
    }

    public BuildZyncDbContext Db { get; }

    public string RunToken => ledger.RunToken;

    public static async Task<M2PostgresSession> OpenAsync()
    {
        var target = M2PostgresAcceptanceGate.Require(
            Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ConnectionVariable),
            Environment.GetEnvironmentVariable(M2PostgresAcceptanceGate.ApprovalVariable));
        var db = Create(target.ConnectionString);
        try
        {
            var connection = db.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            await using (var version = connection.CreateCommand())
            {
                version.CommandText = "SHOW server_version_num";
                var scalar = await version.ExecuteScalarAsync();
                if (scalar is not string text
                    || !int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var serverVersion)
                    || serverVersion < M2PostgresAcceptanceGate.MinimumServerVersionNum)
                {
                    throw new InvalidOperationException("M2 acceptance requires PostgreSQL 16 or newer. The server is left unchanged.");
                }
            }

            await using (var history = connection.CreateCommand())
            {
                history.CommandText = "SELECT COUNT(*) FROM public.\"__EFMigrationsHistory\" WHERE \"MigrationId\" = @id";
                var parameter = history.CreateParameter();
                parameter.ParameterName = "id";
                parameter.Value = M2PostgresAcceptanceGate.LatestMigrationId;
                history.Parameters.Add(parameter);
                var count = await history.ExecuteScalarAsync();
                if (count is not long applied || applied != 1)
                {
                    throw new InvalidOperationException(
                        $"M2 acceptance requires migration {M2PostgresAcceptanceGate.LatestMigrationId} to already be applied. This test does not migrate.");
                }
            }

            return new M2PostgresSession(db, target.ConnectionString, new M2AcceptanceLedger(), ownsCleanup: true);
        }
        catch (Exception exception)
        {
            await db.DisposeAsync();
            if (exception is InvalidOperationException)
            {
                throw;
            }

            throw M2PostgresAcceptanceGate.Report(exception);
        }
    }

    public async Task<M2PostgresSession> BranchAsync()
    {
        var db = Create(connectionString);
        try
        {
            if (db.Database.GetDbConnection().State != ConnectionState.Open)
            {
                await db.Database.OpenConnectionAsync();
            }

            return new M2PostgresSession(db, connectionString, ledger, ownsCleanup: false);
        }
        catch (Exception exception)
        {
            await db.DisposeAsync();
            if (exception is InvalidOperationException)
            {
                throw;
            }

            throw M2PostgresAcceptanceGate.Report(exception);
        }
    }

    public OwnerDraftApplicationService Drafts() =>
        new(new EfOwnerDraftStore(Db), new GuidDraftIdGenerator());

    public DateOnly AcceptanceDate => M2AcceptanceClock.Date;

    public PrivateInvitationApplicationService Invitations() =>
        new(new EfPrivateInvitationStore(Db), new GuidPrivateInvitationIdGenerator(), M2AcceptanceClock.Instance);

    public QuotationApplicationService Quotations() =>
        new(new EfQuotationStore(Db), new GuidQuotationIdGenerator(), new SystemInvitationClock());

    public OwnerQuoteComparisonService Comparison() =>
        new(new EfOwnerQuoteComparisonStore(Db));

    public async Task<string> AddUserAsync(string category)
    {
        var id = ledger.UserPrefix + Guid.NewGuid().ToString("N");
        Db.Users.Add(new User
        {
            Id = id,
            FullName = ledger.Marker,
            Email = id + "@example.invalid",
            Phone = "p" + ledger.RunToken + Guid.NewGuid().ToString("N")[..19],
            AccountCategory = category,
            AccountState = AccountStates.Active,
            RegisteredAt = DateTimeOffset.UtcNow
        });
        ledger.RegisterUser(id);
        ledger.PublishManifest();
        await Task.CompletedTask;
        return id;
    }

    public async Task<Organisation> AddOrganisationAsync(string ownerPmUserId)
    {
        var id = ledger.OrganisationPrefix + Guid.NewGuid().ToString("N");
        var organisation = new Organisation
        {
            Id = id,
            OwnerPmUserId = ownerPmUserId,
            LegalName = ledger.Marker,
            TradingName = "Firm " + ledger.RunToken,
            BusinessRegNo = id,
            CidaGrade = "C3",
            LocationSummary = "Colombo",
            HeadOfficeAddress = "Hidden address",
            ServiceCategories = ["Residential"],
            ServiceDistricts = ["Colombo"],
            VerificationState = ContractorVerificationStates.Verified,
            CreatedAt = DateTimeOffset.UtcNow
        };
        Db.Organisations.Add(organisation);
        ledger.RegisterOrganisation(id);
        ledger.PublishManifest();
        await Task.CompletedTask;
        return organisation;
    }

    public async Task AddMembershipAsync(string userId, string organisationId)
    {
        var id = ledger.MembershipPrefix + Guid.NewGuid().ToString("N");
        Db.Set<OrganisationMembership>().Add(new OrganisationMembership
        {
            Id = id,
            OrgId = organisationId,
            UserId = userId,
            MembershipRole = AccountCategories.ContractorPm,
            Status = "Active",
            CreatedAt = DateTimeOffset.UtcNow
        });
        ledger.RegisterMembership(id);
        ledger.PublishManifest();
        await Task.CompletedTask;
    }

    public async Task<string> CreateDraftAsync(string ownerUserId)
    {
        var created = await Drafts().CreateAsync(new ActorContext
        {
            UserId = ownerUserId,
            Role = ActorRole.Owner
        }, new DraftCreateInput("House", "Colombo", "Borella", "Residential", null, null), DateTimeOffset.UtcNow, CancellationToken.None);
        NoteProject(created.Project!.Id);
        return created.Project.Id;
    }

    public void NoteProject(string id)
    {
        ledger.RegisterProject(id);
        ledger.PublishManifest();
    }

    public void NoteQuotation(string id)
    {
        ledger.RegisterQuotation(id);
        ledger.PublishManifest();
    }

    public void Track(PrivateInvitationOutcome outcome)
    {
        if (outcome.Round is not null)
        {
            ledger.RegisterRound(outcome.Round.Id);
        }

        foreach (var invitation in outcome.Invitations ?? [])
        {
            ledger.RegisterInvitation(invitation.Id);
        }

        ledger.PublishManifest();
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!ownsCleanup)
            {
                return;
            }

            var statements = M2AcceptanceCleanup.Statements(ledger);
            if (statements.Count == 0)
            {
                ledger.DeleteManifest();
                return;
            }

            var connection = Db.Database.GetDbConnection();
            if (connection.State != ConnectionState.Open)
            {
                await connection.OpenAsync();
            }

            foreach (var statement in statements)
            {
                await using var command = connection.CreateCommand();
                command.CommandText = statement.CommandText;
                foreach (var parameter in statement.Parameters)
                {
                    var dbParameter = command.CreateParameter();
                    dbParameter.ParameterName = parameter.Name;
                    dbParameter.Value = parameter.Value;
                    command.Parameters.Add(dbParameter);
                }

                await command.ExecuteNonQueryAsync();
            }

            ledger.DeleteManifest();
        }
        catch (Exception exception) when (exception is not InvalidOperationException)
        {
            throw M2PostgresAcceptanceGate.Report(exception);
        }
        finally
        {
            await Db.DisposeAsync();
        }
    }

    private static BuildZyncDbContext Create(string connectionString) =>
        new(new DbContextOptionsBuilder<BuildZyncDbContext>().UseNpgsql(connectionString, npgsql => npgsql.UseVector()).Options);
}

/// <summary>
/// Noon UTC on a fixed date. Invitation eligibility in the acceptance fixture uses this clock,
/// so the expiry boundary does not depend on the machine clock or midnight.
/// </summary>
internal static class M2AcceptanceClock
{
    public static readonly DateTimeOffset UtcNow = new(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

    public static DateOnly Date { get; } = DateOnly.FromDateTime(UtcNow.UtcDateTime);

    public static IInvitationClock Instance { get; } = new FixedInvitationClock(UtcNow);

    private sealed class FixedInvitationClock(DateTimeOffset utcNow) : IInvitationClock
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
