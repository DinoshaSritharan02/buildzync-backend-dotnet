using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Domain.Tests;

public class OwnerDraftRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_assigns_a_server_project_id_and_the_authenticated_owner()
    {
        var ids = new SequenceIds();
        var created = OwnerDraftRules.Create(Owner("usr_owner_a"), ValidInput(), ids, Now);

        Assert.True(created.Succeeded);
        Assert.Equal("prj_00000000000000000000000000000001", created.Project!.Id);
        Assert.Equal("usr_owner_a", created.Project.OwnerUserId);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, created.Project.Status);
        Assert.Equal(OwnerDraftRules.StoredOrigin, created.Project.OriginType);
        Assert.Null(created.Project.BaselineBudgetMinorUnits);
        Assert.Equal(OwnerDraftRules.PhysicalDurationDefault, created.Project.RequestedHandoverMonths);
        Assert.Equal(RecordVersion.Initial, created.Project.RowVersion);
        Assert.Null(created.Project.PrivateOwnerLinkStatus);
        Assert.Null(created.Project.AwardedContractorOrgId);
        Assert.Equal(1, ids.ProjectIds);
    }

    [Theory]
    [InlineData("Residential")]
    [InlineData("Commercial")]
    [InlineData("Industrial")]
    [InlineData("Villa")]
    [InlineData("Renovation")]
    public void Create_accepts_the_stored_project_types(string projectType)
    {
        var input = ValidInput() with { ProjectType = projectType };
        var created = OwnerDraftRules.Create(Owner("usr_owner_a"), input, new SequenceIds(), Now);

        Assert.True(created.Succeeded);
        Assert.Equal(projectType, created.Project!.ProjectType);
    }

    [Fact]
    public void Create_rejects_a_client_supplied_project_id_before_allocation()
    {
        var ids = new ThrowingIds();
        var input = ValidInput() with { ClientSuppliedProjectId = "prj_client" };
        var created = OwnerDraftRules.Create(Owner("usr_owner_a"), input, ids, Now);

        Assert.Equal(DraftFailures.ClientProjectIdRejected, created.Failure);
        Assert.Null(created.Project);
    }

    [Fact]
    public void Create_rejects_a_client_supplied_owner_even_when_it_matches_the_session()
    {
        var input = ValidInput() with { ClientSuppliedOwnerUserId = "usr_owner_a" };
        var created = OwnerDraftRules.Create(Owner("usr_owner_a"), input, new ThrowingIds(), Now);

        Assert.Equal(DraftFailures.ClientOwnerRejected, created.Failure);
        Assert.Null(created.Project);
    }

    [Fact]
    public void Create_rejects_unauthenticated_and_non_owner_callers()
    {
        var unauthenticated = OwnerDraftRules.Create(new DraftActor(null, null, false), ValidInput(), new ThrowingIds(), Now);
        var contractor = OwnerDraftRules.Create(
            new DraftActor("usr_pm", AccountCategories.ContractorPm, true),
            ValidInput(),
            new ThrowingIds(),
            Now);

        Assert.Equal(DraftFailures.Unauthenticated, unauthenticated.Failure);
        Assert.Equal(DraftFailures.WrongRole, contractor.Failure);
    }

    [Fact]
    public void Create_rejects_missing_or_unknown_metadata()
    {
        var blank = OwnerDraftRules.Create(Owner("usr_owner_a"), ValidInput() with { Title = "  " }, new ThrowingIds(), Now);
        var unknown = OwnerDraftRules.Create(Owner("usr_owner_a"), ValidInput() with { ProjectType = "House" }, new ThrowingIds(), Now);
        var tooLong = OwnerDraftRules.Create(
            Owner("usr_owner_a"),
            ValidInput() with { Title = new string('a', 201) },
            new ThrowingIds(),
            Now);

        Assert.Equal(DraftFailures.InvalidMetadata, blank.Failure);
        Assert.Equal(DraftFailures.InvalidMetadata, unknown.Failure);
        Assert.Equal(DraftFailures.InvalidMetadata, tooLong.Failure);
    }

    [Fact]
    public void Edit_keeps_the_same_project_id_and_owner_and_advances_the_row_version()
    {
        var created = CreateOwned();
        var source = created.Project!;
        var edited = OwnerDraftRules.Edit(
            Owner("usr_owner_a"),
            source,
            new DraftEditInput("Renamed", null, null, null, null, null),
            RecordVersion.Initial,
            Now.AddMinutes(5));

        Assert.True(edited.Succeeded);
        Assert.Equal(source.Id, edited.Project!.Id);
        Assert.Equal(source.OwnerUserId, edited.Project.OwnerUserId);
        Assert.Equal(source.ProjectCode, edited.Project.ProjectCode);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, edited.Project.Status);
        Assert.Equal("Renamed", edited.Project.Title);
        Assert.Equal(source.District, edited.Project.District);
        Assert.Null(edited.Project.BaselineBudgetMinorUnits);
        Assert.Equal(2, edited.Project.RowVersion);
        Assert.Equal(RecordVersion.Initial, source.RowVersion);
        Assert.Equal("Havelock house", source.Title);
    }

    [Fact]
    public void Foreign_owner_cannot_edit_and_the_stored_draft_stays_unchanged()
    {
        var source = CreateOwned().Project!;
        var edited = OwnerDraftRules.Edit(
            Owner("usr_owner_b"),
            source,
            new DraftEditInput("Stolen", null, null, null, null, null),
            RecordVersion.Initial,
            Now);

        Assert.Equal(DraftFailures.NotOwner, edited.Failure);
        Assert.Null(edited.Project);
        Assert.Equal("Havelock house", source.Title);
        Assert.DoesNotContain("Havelock", edited.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unauthenticated_caller_cannot_edit()
    {
        var source = CreateOwned().Project!;
        var edited = OwnerDraftRules.Edit(
            new DraftActor("usr_owner_a", AccountCategories.ProjectOwner, false),
            source,
            new DraftEditInput("Renamed", null, null, null, null, null),
            RecordVersion.Initial,
            Now);

        Assert.Equal(DraftFailures.Unauthenticated, edited.Failure);
        Assert.Equal("Havelock house", source.Title);
    }

    [Fact]
    public void Read_returns_only_the_owners_draft()
    {
        var source = CreateOwned().Project!;
        var owned = OwnerDraftRules.Read(Owner("usr_owner_a"), source);
        var foreign = OwnerDraftRules.Read(Owner("usr_owner_b"), source);
        source.Status = "Active";
        var later = OwnerDraftRules.Read(Owner("usr_owner_a"), source);

        Assert.True(owned.Succeeded);
        Assert.Equal(source.Id, owned.Project!.Id);
        Assert.Equal(DraftFailures.NotOwner, foreign.Failure);
        Assert.Null(foreign.Project);
        Assert.Equal(DraftFailures.NotDraft, later.Failure);
        Assert.Null(later.Project);
    }

    [Fact]
    public void Non_draft_status_cannot_be_edited()
    {
        var source = CreateOwned().Project!;
        source.Status = "Tendering";
        var edited = OwnerDraftRules.Edit(
            Owner("usr_owner_a"),
            source,
            new DraftEditInput("Renamed", null, null, null, null, null),
            RecordVersion.Initial,
            Now);

        Assert.Equal(DraftFailures.NotDraft, edited.Failure);
        Assert.Equal("Havelock house", source.Title);
        Assert.Equal("Tendering", source.Status);
    }

    [Fact]
    public void Status_transitions_and_premature_activation_are_rejected()
    {
        var source = CreateOwned().Project!;
        var transition = OwnerDraftRules.RequestTransition(source, "Active");
        var activation = OwnerDraftRules.RejectPrematureActivation(source, ProjectActivationCause.InvitationAccepted);

        Assert.Equal(DraftFailures.TransitionRejected, transition.Failure);
        Assert.Equal(DraftFailures.TransitionRejected, activation.Failure);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, source.Status);
    }

    [Fact]
    public void Stale_row_version_does_not_overwrite_the_current_draft()
    {
        var source = CreateOwned().Project!;
        var edited = OwnerDraftRules.Edit(
            Owner("usr_owner_a"),
            source,
            new DraftEditInput("Renamed", null, null, null, null, null),
            expectedRowVersion: 4,
            Now);

        Assert.Equal(DraftFailures.StaleVersion, edited.Failure);
        Assert.Equal("Havelock house", source.Title);
        Assert.Equal(RecordVersion.Initial, source.RowVersion);
    }

    [Fact]
    public void Client_cannot_overwrite_the_project_id_or_owner_during_edit()
    {
        var source = CreateOwned().Project!;
        var otherId = OwnerDraftRules.Edit(
            Owner("usr_owner_a"),
            source,
            new DraftEditInput("Renamed", null, null, null, "prj_other", null),
            RecordVersion.Initial,
            Now);
        var otherOwner = OwnerDraftRules.Edit(
            Owner("usr_owner_a"),
            source,
            new DraftEditInput("Renamed", null, null, null, null, "usr_owner_b"),
            RecordVersion.Initial,
            Now);

        Assert.Equal(DraftFailures.ClientProjectIdRejected, otherId.Failure);
        Assert.Equal(DraftFailures.ClientOwnerRejected, otherOwner.Failure);
        Assert.Equal("Havelock house", source.Title);
    }

    [Fact]
    public void Foreign_scope_document_is_denied_without_its_name_or_url()
    {
        var project = CreateOwned().Project!;
        var foreign = new ProjectAttachment
        {
            Id = "att_foreign",
            ProjectId = "prj_other",
            UploaderUserId = "usr_owner_b",
            FileName = "SecretPlan.pdf",
            FileUrl = "https://files.example/secret",
            FileSizeBytes = 10,
            MimeType = "application/pdf",
            Category = "Other",
            CreatedAt = Now
        };

        var denied = OwnerDraftRules.InspectScopeDocument(Owner("usr_owner_a"), project, foreign);
        var absent = OwnerDraftRules.InspectScopeDocument(
            Owner("usr_owner_a"),
            project,
            new ProjectAttachment
            {
                Id = " ",
                ProjectId = project.Id,
                UploaderUserId = "usr_owner_a",
                FileName = "Missing.pdf",
                FileUrl = "https://files.example/missing",
                FileSizeBytes = 1,
                MimeType = "application/pdf",
                Category = "Other",
                CreatedAt = Now
            });

        Assert.Equal(DraftFailures.ForeignDocument, denied.Failure);
        Assert.Equal(DraftFailures.ForeignDocument, absent.Failure);
        Assert.Null(denied.Document);
        Assert.Null(absent.Document);
        Assert.Null(denied.Project);
        Assert.DoesNotContain("SecretPlan.pdf", denied.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("https://files.example/secret", denied.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Missing.pdf", absent.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("https://files.example/missing", absent.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(
            typeof(OwnedScopeDocument).GetProperties(),
            property => property.Name.Contains("Url", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Owned_scope_document_returns_only_the_ids()
    {
        var project = CreateOwned().Project!;
        var owned = new ProjectAttachment
        {
            Id = "att_owned",
            ProjectId = project.Id,
            UploaderUserId = "usr_owner_a",
            FileName = "Plan.pdf",
            FileUrl = "https://files.example/plan",
            FileSizeBytes = 10,
            MimeType = "application/pdf",
            Category = "ArchitecturalDrawing",
            CreatedAt = Now
        };

        var allowed = OwnerDraftRules.InspectScopeDocument(Owner("usr_owner_a"), project, owned);

        Assert.True(allowed.Succeeded);
        Assert.Equal(owned.Id, allowed.Document!.AttachmentId);
        Assert.Equal(project.Id, allowed.Document.ProjectId);
        Assert.DoesNotContain("https://files.example/plan", allowed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Generated_ids_follow_the_existing_prefix_and_fit_the_columns()
    {
        var ids = new GuidDraftIdGenerator();
        var first = ids.NewProjectId();
        var second = ids.NewProjectId();
        var code = ids.NewProjectCode();

        Assert.StartsWith("prj_", first, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
        Assert.InRange(first.Length, 1, 64);
        Assert.Equal(32, code.Length);
    }

    private static DraftOutcome CreateOwned() =>
        OwnerDraftRules.Create(Owner("usr_owner_a"), ValidInput(), new SequenceIds(), Now);

    private static DraftActor Owner(string userId) =>
        new(userId, AccountCategories.ProjectOwner, true);

    private static DraftCreateInput ValidInput() =>
        new("Havelock house", "Colombo", "Park Street", "Residential", null, null);

    private sealed class SequenceIds : IDraftIdGenerator
    {
        public int ProjectIds { get; private set; }

        public string NewProjectId()
        {
            ProjectIds++;
            return "prj_" + ProjectIds.ToString("x32");
        }

        public string NewProjectCode() => ProjectIds.ToString("x32");
    }

    private sealed class ThrowingIds : IDraftIdGenerator
    {
        public string NewProjectId() => throw new InvalidOperationException("Project id allocation is not allowed.");

        public string NewProjectCode() => throw new InvalidOperationException("Project code allocation is not allowed.");
    }
}
