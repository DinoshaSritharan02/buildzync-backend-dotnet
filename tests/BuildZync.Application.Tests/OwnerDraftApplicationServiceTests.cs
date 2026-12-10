using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Identity;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Shared;

namespace BuildZync.Application.Tests;

public class OwnerDraftApplicationServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Create_then_read_and_edit_keeps_one_project_id_and_owner()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(Owner("usr_owner_a"), ValidInput(), Now, CancellationToken.None);
        var id = created.Project!.Id;

        var read = await service.ReadAsync(Owner("usr_owner_a"), id, CancellationToken.None);
        var edited = await service.EditAsync(
            Owner("usr_owner_a"),
            id,
            new DraftEditInput("Renamed", null, null, null, null, null),
            RecordVersion.Initial,
            Now.AddMinutes(1),
            CancellationToken.None);
        var reread = await service.ReadAsync(Owner("usr_owner_a"), id, CancellationToken.None);

        Assert.True(created.Succeeded);
        Assert.Equal(id, read.Project!.Id);
        Assert.Equal(id, edited.Project!.Id);
        Assert.Equal("usr_owner_a", edited.Project.OwnerUserId);
        Assert.Equal("Renamed", reread.Project!.Title);
        Assert.Equal(2, reread.Project.RowVersion);
        Assert.Equal(OwnerDraftRules.StoredDraftStatus, reread.Project.Status);
        Assert.Null(reread.Project.BaselineBudgetMinorUnits);
        Assert.Equal(1, store.Count);
        Assert.Equal(1, store.InsertCount);
        Assert.Equal(1, store.UpdateCount);
    }

    [Fact]
    public async Task An_id_collision_does_not_insert_a_second_row_or_return_the_stored_draft()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new FixedIds());
        var first = await service.CreateAsync(
            Owner("usr_owner_a"),
            ValidInput("First title"),
            Now,
            CancellationToken.None);
        var second = await service.CreateAsync(
            Owner("usr_owner_a"),
            ValidInput("Second title"),
            Now.AddMinutes(1),
            CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.Equal(DraftFailures.IdConflict, second.Failure);
        Assert.Null(second.Project);
        Assert.DoesNotContain("First title", second.Message, StringComparison.Ordinal);
        Assert.Equal(1, store.Count);
        Assert.Equal(1, store.InsertCount);
        Assert.Equal("First title", (await store.FindAsync(first.Project!.Id, CancellationToken.None))!.Title);
    }

    [Fact]
    public async Task An_id_collision_with_another_owner_does_not_disclose_the_stored_draft()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new FixedIds());
        var first = await service.CreateAsync(
            Owner("usr_owner_a"),
            ValidInput("Secret title"),
            Now,
            CancellationToken.None);
        var second = await service.CreateAsync(
            Owner("usr_owner_b"),
            ValidInput("Other title"),
            Now.AddMinutes(1),
            CancellationToken.None);

        Assert.True(first.Succeeded);
        Assert.Equal(DraftFailures.IdConflict, second.Failure);
        Assert.Null(second.Project);
        Assert.DoesNotContain("Secret title", second.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("usr_owner_a", second.Message, StringComparison.Ordinal);
        Assert.Equal("Secret title", (await service.ReadAsync(Owner("usr_owner_a"), first.Project!.Id, CancellationToken.None)).Project!.Title);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public async Task Client_supplied_identity_is_rejected_and_nothing_is_stored()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(
            Owner("usr_owner_a"),
            ValidInput() with { ClientSuppliedProjectId = "prj_client", ClientSuppliedOwnerUserId = "usr_owner_a" },
            Now,
            CancellationToken.None);

        Assert.Equal(DraftFailures.ClientProjectIdRejected, created.Failure);
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task Two_creates_with_distinct_ids_remain_two_drafts()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var first = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("One"), Now, CancellationToken.None);
        var second = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("Two"), Now, CancellationToken.None);

        Assert.NotEqual(first.Project!.Id, second.Project!.Id);
        Assert.Equal(2, store.Count);
    }

    [Fact]
    public async Task Foreign_owner_read_and_edit_return_no_draft_body()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("Private"), Now, CancellationToken.None);

        var read = await service.ReadAsync(Owner("usr_owner_b"), created.Project!.Id, CancellationToken.None);
        var edit = await service.EditAsync(
            Owner("usr_owner_b"),
            created.Project.Id,
            new DraftEditInput("Stolen", null, null, null, null, null),
            RecordVersion.Initial,
            Now,
            CancellationToken.None);
        var stored = await service.ReadAsync(Owner("usr_owner_a"), created.Project.Id, CancellationToken.None);

        Assert.Equal(DraftFailures.NotOwner, read.Failure);
        Assert.Equal(DraftFailures.NotOwner, edit.Failure);
        Assert.Null(read.Project);
        Assert.Null(edit.Project);
        Assert.Equal("Private", stored.Project!.Title);
        Assert.DoesNotContain("Private", read.Message, StringComparison.Ordinal);
        Assert.Equal(0, store.UpdateCount);
    }

    [Fact]
    public async Task Unauthenticated_and_wrong_role_callers_cannot_mutate()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("Kept"), Now, CancellationToken.None);

        var anonymous = await service.EditAsync(
            null,
            created.Project!.Id,
            new DraftEditInput("Changed", null, null, null, null, null),
            RecordVersion.Initial,
            Now,
            CancellationToken.None);
        var contractor = await service.CreateAsync(
            new ActorContext { UserId = "usr_pm", Role = ActorRole.ContractorPm },
            ValidInput("Other"),
            Now,
            CancellationToken.None);

        Assert.Equal(DraftFailures.Unauthenticated, anonymous.Failure);
        Assert.Equal(DraftFailures.WrongRole, contractor.Failure);
        Assert.Equal(1, store.Count);
        Assert.Equal(0, store.UpdateCount);
    }

    [Fact]
    public async Task Invalid_metadata_and_non_draft_status_do_not_write()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("Kept"), Now, CancellationToken.None);
        var invalid = await service.EditAsync(
            Owner("usr_owner_a"),
            created.Project!.Id,
            new DraftEditInput(" ", null, null, null, null, null),
            RecordVersion.Initial,
            Now,
            CancellationToken.None);

        store.Mutate(created.Project.Id, project => project.Status = "Active");
        var blocked = await service.EditAsync(
            Owner("usr_owner_a"),
            created.Project.Id,
            new DraftEditInput("Changed", null, null, null, null, null),
            RecordVersion.Initial,
            Now,
            CancellationToken.None);

        Assert.Equal(DraftFailures.InvalidMetadata, invalid.Failure);
        Assert.Equal(DraftFailures.NotDraft, blocked.Failure);
        Assert.Equal(0, store.UpdateCount);
        Assert.Equal("Kept", (await store.FindAsync(created.Project.Id, CancellationToken.None))!.Title);
        Assert.Equal("Active", (await store.FindAsync(created.Project.Id, CancellationToken.None))!.Status);
    }

    [Fact]
    public async Task A_newer_stored_version_is_not_overwritten()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("Current"), Now, CancellationToken.None);
        store.BeforeUpdate = () => store.Mutate(created.Project!.Id, project =>
        {
            project.Title = "Newer";
            project.RowVersion = 2;
        });

        var stale = await service.EditAsync(
            Owner("usr_owner_a"),
            created.Project!.Id,
            new DraftEditInput("Lost", null, null, null, null, null),
            RecordVersion.Initial,
            Now,
            CancellationToken.None);
        var stored = await store.FindAsync(created.Project.Id, CancellationToken.None);

        Assert.Equal(DraftFailures.StaleVersion, stale.Failure);
        Assert.Equal("Newer", stored!.Title);
        Assert.Equal(2, stored.RowVersion);
        Assert.Equal(0, store.UpdateCount);
    }

    [Fact]
    public async Task Another_owners_attachment_is_not_exposed()
    {
        var store = new InMemoryOwnerDraftStore();
        var service = new OwnerDraftApplicationService(store, new GuidDraftIdGenerator());
        var created = await service.CreateAsync(Owner("usr_owner_a"), ValidInput("Mine"), Now, CancellationToken.None);
        var foreign = new ProjectAttachment
        {
            Id = "att_foreign",
            ProjectId = "prj_other",
            UploaderUserId = "usr_owner_b",
            FileName = "SecretPlan.pdf",
            FileUrl = "https://files.example/secret",
            FileSizeBytes = 12,
            MimeType = "application/pdf",
            Category = "Other",
            CreatedAt = Now
        };

        var denied = service.InspectScopeDocument(Owner("usr_owner_a"), created.Project!, foreign);

        Assert.Equal(DraftFailures.ForeignDocument, denied.Failure);
        Assert.Null(denied.Document);
        Assert.Null(denied.Project);
        Assert.DoesNotContain("SecretPlan.pdf", denied.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("https://files.example/secret", denied.Message, StringComparison.Ordinal);
    }

    private static ActorContext Owner(string userId) => new()
    {
        UserId = userId,
        Role = ActorRole.Owner
    };

    private static DraftCreateInput ValidInput(string title = "Havelock house") =>
        new(title, "Colombo", "Park Street", "Residential", null, null);

    private sealed class FixedIds : IDraftIdGenerator
    {
        public string NewProjectId() => "prj_" + new string('a', 32);

        public string NewProjectCode() => new string('b', 32);
    }

    private sealed class InMemoryOwnerDraftStore : IOwnerDraftStore
    {
        private readonly Dictionary<string, Project> rows = new(StringComparer.Ordinal);

        public int InsertCount { get; private set; }

        public int UpdateCount { get; private set; }

        public int Count => rows.Count;

        public Action? BeforeUpdate { get; set; }

        public Task<Project?> FindAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(rows.TryGetValue(projectId, out var project) ? Clone(project) : null);

        public Task<bool> InsertIfAbsentAsync(Project project, CancellationToken cancellationToken)
        {
            if (!rows.TryAdd(project.Id, Clone(project)))
            {
                return Task.FromResult(false);
            }

            InsertCount++;
            return Task.FromResult(true);
        }

        public Task UpdateAsync(Project project, long originalRowVersion, CancellationToken cancellationToken)
        {
            BeforeUpdate?.Invoke();
            if (!rows.TryGetValue(project.Id, out var stored) || stored.RowVersion != originalRowVersion)
            {
                throw new OwnerDraftConcurrencyConflictException();
            }

            rows[project.Id] = Clone(project);
            UpdateCount++;
            return Task.CompletedTask;
        }

        public void Mutate(string projectId, Action<Project> change)
        {
            change(rows[projectId]);
        }

        private static Project Clone(Project project) =>
            new()
            {
                Id = project.Id,
                OwnerUserId = project.OwnerUserId,
                AwardedContractorOrgId = project.AwardedContractorOrgId,
                Title = project.Title,
                ProjectCode = project.ProjectCode,
                ProjectType = project.ProjectType,
                Location = project.Location,
                District = project.District,
                StartDate = project.StartDate,
                ExpectedCompletionDate = project.ExpectedCompletionDate,
                RequestedHandoverMonths = project.RequestedHandoverMonths,
                CurrentPhase = project.CurrentPhase,
                BaselineBudgetMinorUnits = project.BaselineBudgetMinorUnits,
                ApprovedContractMinorUnits = project.ApprovedContractMinorUnits,
                TotalPaidMinorUnits = project.TotalPaidMinorUnits,
                Status = project.Status,
                DraftReadinessPct = project.DraftReadinessPct,
                IsPrivateTender = project.IsPrivateTender,
                CreatedAt = project.CreatedAt,
                UpdatedAt = project.UpdatedAt,
                OriginType = project.OriginType,
                PrivateOwnerLinkStatus = project.PrivateOwnerLinkStatus,
                OwnerRequiredStartDate = project.OwnerRequiredStartDate,
                RowVersion = project.RowVersion
            };
    }
}
