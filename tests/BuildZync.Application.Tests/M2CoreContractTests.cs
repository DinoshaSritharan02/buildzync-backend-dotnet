using System.Text.Json;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender.Comparison;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;

namespace BuildZync.Application.Tests;

public sealed class M2CoreContractTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Fact]
    public void Route_catalog_matches_the_unsigned_fixture_and_stays_unpublished()
    {
        var fixture = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ContractFixtures", "m2-core-route-catalog.json"));
        var document = JsonSerializer.Deserialize<CatalogFixture>(fixture, Json);
        Assert.NotNull(document);
        Assert.Equal(TenderContractMaturity.ApprovedUnpublished, document.Maturity);
        Assert.Equal(TenderCoreRouteCatalog.Operations.Count, document.Operations.Count);
        Assert.DoesNotContain(TenderCoreRouteCatalog.Operations, operation => operation.Published);
        for (var index = 0; index < document.Operations.Count; index++)
        {
            var expected = TenderCoreRouteCatalog.Operations[index];
            var actual = document.Operations[index];
            Assert.Equal(expected.Method, actual.Method);
            Assert.Equal(expected.Path, actual.Path);
            Assert.False(actual.Published);
            Assert.Equal(expected.RegisterStatus, actual.RegisterStatus);
        }

        Assert.Equal(TenderCoreRouteCatalog.ApprovedUnpublished, TenderCoreRouteCatalog.AcceptProposal.Approval);
        Assert.Equal(TenderCoreRouteCatalog.RegisterApproved, TenderCoreRouteCatalog.AcceptProposal.RegisterStatus);
        Assert.False(TenderCoreRouteCatalog.AcceptProposal.Published);
        Assert.Equal(
            "OwnerQuoteComparisonService.ReadSubmittedAsync",
            TenderCoreRouteCatalog.Operations.Single(operation => operation.Path == "/v1/owner/quotations/{quotationId}").ApplicationService);
    }

    [Fact]
    public void Problems_share_one_not_found_shape_and_drop_internal_text()
    {
        var owner = TenderProblemMapper.FromFailure("not-owner", "trace-1");
        var missing = TenderProblemMapper.FromFailure("not-found", "trace-1");
        Assert.Equal(404, owner.Status);
        Assert.Equal("not-found", owner.Code);
        Assert.Equal(missing.Code, owner.Code);
        Assert.Equal(missing.Title, owner.Title);
        Assert.Equal("about:blank", owner.Type);
        var problemJson = JsonSerializer.Serialize(owner, Json);
        Assert.Contains("\"code\":\"not-found\"", problemJson, StringComparison.Ordinal);
        Assert.DoesNotContain("errorCode", problemJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Secret house", JsonSerializer.Serialize(owner, Json), StringComparison.Ordinal);

        var stale = TenderProblemMapper.FromFailure("stale-version", "trace-2");
        Assert.Equal(412, stale.Status);
        Assert.Equal("stale-version", stale.Code);

        var unknown = TenderProblemMapper.FromFailure("Secret house", "trace-3");
        Assert.Equal(500, unknown.Status);
        Assert.Equal("unavailable", unknown.Code);
        Assert.DoesNotContain("Secret house", unknown.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void If_match_accepts_only_a_strong_positive_token()
    {
        Assert.Equal("precondition-required", TenderPreconditions.ParseIfMatch(null).Failure);
        Assert.Equal("precondition-required", TenderPreconditions.ParseIfMatch("  ").Failure);
        Assert.Equal("precondition-malformed", TenderPreconditions.ParseIfMatch("1").Failure);
        Assert.Equal("precondition-malformed", TenderPreconditions.ParseIfMatch("W/\"1\"").Failure);
        Assert.Equal("precondition-malformed", TenderPreconditions.ParseIfMatch("\"0\"").Failure);
        var parsed = TenderPreconditions.ParseIfMatch("\"12\"");
        Assert.True(parsed.Succeeded);
        Assert.Equal(12, parsed.RowVersion);
        Assert.Equal("\"12\"", TenderPreconditions.StrongETag(12));
    }

    [Fact]
    public void Draft_mapping_hides_the_physical_duration_and_rejects_unapproved_money()
    {
        var created = TenderRequestMaps.CreateDraft(new OwnerProjectWriteRequest
        {
            Title = " House ",
            District = "Colombo",
            Location = "Borella",
            ProjectType = "Residential"
        });
        Assert.True(created.Accepted);
        Assert.Equal("House", created.Value!.Title);
        Assert.Null(created.Value.ClientSuppliedOwnerUserId);

        var budget = TenderRequestMaps.CreateDraft(new OwnerProjectWriteRequest
        {
            Title = "House",
            District = "Colombo",
            Location = "Borella",
            ProjectType = "Residential",
            BudgetMinorUnits = "0",
            ScopeDescription = "Replace the roof",
            EstimatedAreaSqFt = 2500,
            FinishTier = "Semi-Luxury",
            CoverPhotoAsset = "assets/hero.png",
            Attachments = ["plan.pdf"],
            RequestedHandoverMonths = OwnerDraftRules.PhysicalDurationDefault
        });
        Assert.Equal("field-not-persisted", budget.Failure);
        Assert.Contains("budgetMinorUnits", budget.Detail, StringComparison.Ordinal);
        Assert.Contains("scopeDescription", budget.Detail, StringComparison.Ordinal);
        Assert.Contains("attachments", budget.Detail, StringComparison.Ordinal);
        Assert.Equal("search-unsupported", TenderRequestMaps.Directory(new ContractorDirectoryQuery { Search = "villa", SavedOnly = true }).Failure);

        var detail = TenderResponseMaps.Project(SampleProject());
        Assert.Null(detail.RequestedHandoverMonths);
        Assert.Null(detail.BaselineBudgetMinorUnits);
        Assert.Equal("\"1\"", detail.ETag);
        Assert.Equal(OwnerDraftRules.PhysicalDurationDefault, SampleProject().RequestedHandoverMonths);
    }

    [Fact]
    public void Tender_and_quotation_maps_keep_unapproved_policies_unchanged()
    {
        Assert.False(TenderRequestMaps.RejectPastSubmissionDeadline);
        Assert.False(TenderRequestMaps.QuotationRequiresAcceptedInvitation);
        var issued = TenderRequestMaps.Issue("prj_1", new TenderIssueRequest
        {
            Mode = InvitationKinds.DirectQuotation,
            ContractorOrgIds = ["org_a"],
            SubmissionDeadline = "2020-01-01"
        });
        Assert.True(issued.Accepted);
        Assert.Equal(new DateOnly(2020, 1, 1), issued.Value!.SubmissionDeadline);
        Assert.Equal("invalid-metadata", TenderRequestMaps.Issue("prj_1", new TenderIssueRequest
        {
            Mode = "Direct",
            ContractorOrgIds = ["org_a"],
            SubmissionDeadline = "2026-12-15"
        }).Failure);
        Assert.Equal("idempotency-unsupported", TenderRequestMaps.Issue("prj_1", new TenderIssueRequest
        {
            Mode = InvitationKinds.Competitive,
            ContractorOrgIds = ["org_a", "org_b"],
            SubmissionDeadline = "2026-12-15",
            IdempotencyKey = "retry-1"
        }).Failure);

        Assert.Equal("reason-code-unsupported", TenderRequestMaps.Decline("tin_1", new TenderDeclineRequest
        {
            Explanation = "Capacity is full",
            ReasonCode = "BUSY"
        }).Failure);
        var accepted = TenderRequestMaps.Accept("tin_1", null);
        Assert.Equal(InvitationDecisions.Accept, accepted.Value!.Decision);
        Assert.Null(accepted.Value.ClientSuppliedOrganisationId);
        Assert.Equal("invalid-metadata", TenderRequestMaps.Accept("tin_1", new TenderAcceptRequest()).Failure);
        Assert.Equal("invalid-metadata", TenderRequestMaps.Accept("tin_1", new TenderAcceptRequest { OrganisationId = "org_forged" }).Failure);

        Assert.Equal("duration-unit-unsupported", TenderRequestMaps.Quotation("tin_1", new QuotationWriteRequest
        {
            EstimatedDurationDays = 90,
            ProposedDurationMonths = 3
        }).Failure);
        var quoted = TenderRequestMaps.Quotation("tin_1", new QuotationWriteRequest
        {
            ProposedDurationMonths = 3,
            PaymentTermsText = "Milestone",
            ValidityDays = 14,
            BoqLines =
            [
                new QuotationLineRequest { ItemCode = "A", Description = "Concrete", Unit = "m3", Quantity = "1", AmountMinorUnits = null },
                new QuotationLineRequest { ItemCode = "B", Description = "Zero", Unit = "item", Quantity = "1", AmountMinorUnits = "0" }
            ]
        });
        Assert.Null(quoted.Value!.Lines![0].AmountMinorUnits);
        Assert.Equal("0", quoted.Value.Lines[1].AmountMinorUnits);
        Assert.False(TenderRequestMaps.SessionCanOwn(new ActorContext { UserId = "usr_pm", Role = ActorRole.ContractorPm, OrganisationId = "org_forged" }, "org_forged"));
        Assert.False(TenderActorRules.TrustActorOrganisationId);
    }

    [Fact]
    public void Comparison_returns_one_round_and_preserves_an_unpriced_line()
    {
        var outcome = OwnerComparisonOutcome.Ready("prj_1",
        [
            new ComparedBid("tin_a", "rnd_1", "org_a", "Firm A", "C3", true, "qte_1", 1, null, "usr_pm", 0, 3, 14, true, true,
            [
                new ComparedLine("qli_1", "A", "Concrete", "m3", 1m, null, null, false, 0)
            ]),
            new ComparedBid("tin_b", "rnd_2", "org_b", "Firm B", "C3", true, "qte_2", 1, null, "usr_pm_b", 2500, 3, 14, false, true, [])
        ]);

        var first = TenderResponseMaps.Comparison(outcome, "rnd_1");
        Assert.Equal(["tin_a"], first.Value!.Bids.Select(bid => bid.InvitationId).ToArray());
        Assert.Null(first.Value.Bids[0].Lines[0].AmountMinorUnits);
        Assert.True(first.Value.Bids[0].SelectionReady);
        Assert.Equal("tender-id-required", TenderResponseMaps.Comparison(outcome, null).Failure);
        Assert.Empty(TenderResponseMaps.Comparison(outcome, "rnd_missing").Value!.Bids);

        var card = TenderResponseMaps.Directory(
        [
            new ContractorPublicCard("org_a", "Firm A", "C3", "Colombo", ["Residential"], ["Colombo"], 8, null, null, 0, 4, null, null, null, "Verified")
        ]);
        Assert.False(card.PageApplied);
        Assert.Equal("Firm A", card.Items[0].TradingName);
        Assert.Equal("pagination-unsupported", TenderRequestMaps.Directory(new ContractorDirectoryQuery { Page = 2 }).Failure);
    }

    private static Project SampleProject() => new()
    {
        Id = "prj_1",
        ProjectCode = new string('b', 32),
        Title = "House",
        District = "Colombo",
        Location = "Borella",
        ProjectType = "Residential",
        Status = "Draft",
        RequestedHandoverMonths = OwnerDraftRules.PhysicalDurationDefault,
        BaselineBudgetMinorUnits = null,
        CreatedAt = DateTimeOffset.Parse("2026-11-26T08:00:00Z"),
        UpdatedAt = DateTimeOffset.Parse("2026-11-26T08:00:00Z"),
        RowVersion = 1
    };

    private sealed record CatalogFixture(string Maturity, IReadOnlyList<CatalogOperation> Operations);

    private sealed record CatalogOperation(string Method, string Path, bool Published, string Approval, string RegisterStatus);
}
