using System.Security.Claims;
using System.Text;
using System.Text.Json;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.OwnerDrafts;
using BuildZync.Application.Features.OwnerQuoteComparison;
using BuildZync.Application.Features.PrivateInvitations;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects.OwnerDraft;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Tender.PrivateInvitation;
using BuildZync.Infrastructure.Identity;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace BuildZync.IntegrationTests;

public sealed class M2ApprovedHandlerHostTests
{
    [Fact]
    public void Approved_handlers_stay_unmounted_on_the_host_entry_point()
    {
        Assert.False(M2ApprovedEndpointMap.MountedOnHost);
        Assert.False(M2CoreEndpoints.RoutesPublished);
        Assert.False(SessionProductionGate.IssuanceApproved);
        Assert.Throws<InvalidOperationException>(() => M2ApprovedEndpointMap.MapApprovedM2Handlers(new StubEndpoints()));
    }

    [Fact]
    public void Direct_registration_is_refused_while_publication_is_disabled()
    {
        var endpoints = new StubEndpoints();
        var registered = Assert.Throws<InvalidOperationException>(() => M2ApprovedEndpointMap.Register(endpoints));
        var mapped = Assert.Throws<InvalidOperationException>(() => endpoints.MapApprovedM2Handlers());
        Assert.Empty(endpoints.DataSources);
        Assert.Contains("unmounted", registered.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("unmounted", mapped.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(M2ApprovedEndpointMap.MountedOnHost);
        Assert.False(M2CoreEndpoints.RoutesPublished);
    }

    [Fact]
    public async Task Handler_requires_the_session_resolver_and_returns_the_strong_etag()
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", "usr_owner"),
            new Claim("sid", "family_1"),
            new Claim("org", "org_forged")
        ], authenticationType: "Bearer"));
        http.RequestServices = new ResolverServices(new CategoryResolver(AccountCategories.ProjectOwner));

        var result = await M2ApprovedHandlers.CreateProject(
            http,
            new OwnerProjectWriteRequest
            {
                Title = "House",
                District = "Colombo",
                Location = "Borella",
                ProjectType = "Residential",
                OwnerUserId = "usr_forged"
            },
            HandlerOperations(),
            CancellationToken.None);
        await result.ExecuteAsync(http);

        Assert.Equal(StatusCodes.Status400BadRequest, http.Response.StatusCode);
        http.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<JsonElement>(http.Response.Body);
        Assert.Equal("client-owner-rejected", problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty("errorCode", out _));

        var granted = new DefaultHttpContext { RequestServices = http.RequestServices };
        granted.Response.Body = new MemoryStream();
        granted.User = http.User;
        var created = await M2ApprovedHandlers.CreateProject(
            granted,
            new OwnerProjectWriteRequest
            {
                Title = "House",
                District = "Colombo",
                Location = "Borella",
                ProjectType = "Residential"
            },
            HandlerOperations(),
            CancellationToken.None);
        await created.ExecuteAsync(granted);
        Assert.Equal(StatusCodes.Status201Created, granted.Response.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(granted.Response.Headers.ETag.ToString()));
        Assert.StartsWith("\"", granted.Response.Headers.ETag.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_principal_without_an_active_session_stays_unauthenticated()
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("sub", "usr_owner"), new Claim("sid", "family_1")],
            authenticationType: "Bearer"));
        http.RequestServices = new ResolverServices(new CategoryResolver(null));
        var result = await M2ApprovedHandlers.ReadProject(http, "prj_1", HandlerOperations(), CancellationToken.None);
        await result.ExecuteAsync(http);
        Assert.Equal(StatusCodes.Status401Unauthorized, http.Response.StatusCode);

        var anonymous = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        var missing = await M2SessionActor.ResolveAsync(anonymous, CancellationToken.None);
        Assert.False(missing.Authenticated);
        Assert.Null(missing.Actor);
    }

    [Fact]
    public async Task Accept_with_no_body_succeeds_for_the_member_and_denies_a_non_member()
    {
        var invitations = new AcceptMemory();
        var member = ContractorContext("usr_pm");
        member.Request.ContentLength = 0;
        var accepted = await M2ApprovedHandlers.AcceptInvitation(member, "tin_1", AcceptOperations(invitations), CancellationToken.None);
        await accepted.ExecuteAsync(member);
        Assert.Equal(StatusCodes.Status200OK, member.Response.StatusCode);
        Assert.Equal("Accepted", invitations.Invitation.Status);
        member.Response.Body.Position = 0;
        var receipt = await JsonSerializer.DeserializeAsync<JsonElement>(member.Response.Body);
        Assert.Equal("tin_1", receipt.GetProperty("invitationId").GetString());
        Assert.False(receipt.TryGetProperty("errorCode", out _));

        invitations.Invitation.Status = InvitationStatuses.Invited;
        invitations.Invitation.AcceptedAt = null;
        var stranger = ContractorContext("usr_stranger");
        var denied = await M2ApprovedHandlers.AcceptInvitation(stranger, "tin_1", AcceptOperations(invitations), CancellationToken.None);
        await denied.ExecuteAsync(stranger);
        Assert.Equal(StatusCodes.Status404NotFound, stranger.Response.StatusCode);
        Assert.Equal(InvitationStatuses.Invited, invitations.Invitation.Status);
        stranger.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<JsonElement>(stranger.Response.Body);
        Assert.Equal("not-found", problem.GetProperty("code").GetString());

        var anonymous = new DefaultHttpContext { Response = { Body = new MemoryStream() } };
        anonymous.Request.ContentType = "application/json";
        anonymous.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes("{\"organisationId\":\"org_forged\"}"));
        anonymous.Request.ContentLength = anonymous.Request.Body.Length;
        var unauthenticated = await M2ApprovedHandlers.AcceptInvitation(anonymous, "tin_1", AcceptOperations(invitations), CancellationToken.None);
        await unauthenticated.ExecuteAsync(anonymous);
        Assert.Equal(StatusCodes.Status401Unauthorized, anonymous.Response.StatusCode);
        Assert.Equal(InvitationStatuses.Invited, invitations.Invitation.Status);
    }

    [Theory]
    [InlineData("application/json", "{}")]
    [InlineData("application/json", "{\"extra\":1}")]
    [InlineData("application/json", "{\"organisationId\":\"org_forged\"}")]
    [InlineData("application/json", "")]
    [InlineData(null, "body")]
    public async Task Accept_rejects_a_present_body_or_content_type(string? contentType, string body)
    {
        var invitations = new AcceptMemory();
        var http = ContractorContext("usr_pm");
        var bytes = Encoding.UTF8.GetBytes(body);
        http.Request.Body = new MemoryStream(bytes);
        http.Request.ContentLength = bytes.Length;
        if (contentType is not null)
        {
            http.Request.ContentType = contentType;
        }

        var result = await M2ApprovedHandlers.AcceptInvitation(http, "tin_1", AcceptOperations(invitations), CancellationToken.None);
        await result.ExecuteAsync(http);
        Assert.Equal(StatusCodes.Status400BadRequest, http.Response.StatusCode);
        Assert.Equal(InvitationStatuses.Invited, invitations.Invitation.Status);
        http.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<JsonElement>(http.Response.Body);
        Assert.Equal("invalid-metadata", problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty("errorCode", out _));
    }

    [Fact]
    public async Task Accept_rejects_a_chunked_body_when_content_length_is_unknown()
    {
        var invitations = new AcceptMemory();
        var http = ContractorContext("usr_pm");
        http.Request.Body = new OneShotBodyStream(Encoding.UTF8.GetBytes("{\"organisationId\":\"org_forged\"}"));
        http.Request.ContentLength = null;
        http.Request.Headers.TransferEncoding = "chunked";

        var result = await M2ApprovedHandlers.AcceptInvitation(http, "tin_1", AcceptOperations(invitations), CancellationToken.None);
        await result.ExecuteAsync(http);
        Assert.Equal(StatusCodes.Status400BadRequest, http.Response.StatusCode);
        Assert.Equal(InvitationStatuses.Invited, invitations.Invitation.Status);
        http.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<JsonElement>(http.Response.Body);
        Assert.Equal("invalid-metadata", problem.GetProperty("code").GetString());
    }

    [Fact(Skip = M2LiveBearerReadiness.SkipReason)]
    public void Live_bearer_denies_a_foreign_owner_and_a_non_member_contractor()
    {
        throw new InvalidOperationException(M2LiveBearerReadiness.SkipReason);
    }

    private static M2ApprovedOperations AcceptOperations(AcceptMemory invitations) =>
        new(
            new OwnerDraftApplicationService(new EmptyDraftStore(), new GuidDraftIdGenerator()),
            new PrivateInvitationApplicationService(
                invitations,
                new GuidPrivateInvitationIdGenerator(),
                new FixedClock()),
            new OwnerQuoteComparisonService(new EmptyComparisonStore()));

    private static DefaultHttpContext ContractorContext(string userId)
    {
        var http = new DefaultHttpContext();
        http.Response.Body = new MemoryStream();
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim("sub", userId),
            new Claim("sid", "family_1"),
            new Claim("org", "org_forged")
        ], authenticationType: "Bearer"));
        http.RequestServices = new ResolverServices(new CategoryResolver(AccountCategories.ContractorPm));
        return http;
    }

    private static M2ApprovedOperations HandlerOperations() =>
        new(
            new BuildZync.Application.Features.OwnerDrafts.OwnerDraftApplicationService(
                new EmptyDraftStore(),
                new BuildZync.Domain.Modules.Projects.OwnerDraft.GuidDraftIdGenerator()),
            new BuildZync.Application.Features.PrivateInvitations.PrivateInvitationApplicationService(
                new EmptyInvitationStore(),
                new BuildZync.Domain.Modules.Tender.PrivateInvitation.GuidPrivateInvitationIdGenerator(),
                new BuildZync.Application.Features.PrivateInvitations.SystemInvitationClock()),
            new BuildZync.Application.Features.OwnerQuoteComparison.OwnerQuoteComparisonService(new EmptyComparisonStore()));

    private sealed class CategoryResolver(string? category) : IActiveSessionStateResolver
    {
        public ValueTask<ActiveSessionState?> ResolveAsync(
            string canonicalUserId,
            string sessionFamilyId,
            CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(category is null ? null : new ActiveSessionState(category));
    }

    private sealed class ResolverServices(IActiveSessionStateResolver resolver) : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IActiveSessionStateResolver) ? resolver : null;
    }

    private sealed class StubEndpoints : IEndpointRouteBuilder
    {
        public IApplicationBuilder CreateApplicationBuilder() => throw new NotSupportedException();

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IServiceProvider ServiceProvider { get; } = new ResolverServices(new CategoryResolver(null));
    }

    private sealed class EmptyDraftStore : BuildZync.Application.Features.OwnerDrafts.IOwnerDraftStore
    {
        private readonly Dictionary<string, BuildZync.Domain.Modules.Projects.Project> projects = new(StringComparer.Ordinal);

        public Task<BuildZync.Domain.Modules.Projects.Project?> FindAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult(projects.TryGetValue(projectId, out var project) ? project : null);

        public Task<bool> InsertIfAbsentAsync(BuildZync.Domain.Modules.Projects.Project project, CancellationToken cancellationToken)
        {
            projects[project.Id] = project;
            return Task.FromResult(true);
        }

        public Task UpdateAsync(BuildZync.Domain.Modules.Projects.Project project, long originalRowVersion, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class EmptyInvitationStore : BuildZync.Application.Features.PrivateInvitations.IPrivateInvitationStore
    {
        public Task<BuildZync.Domain.Modules.Projects.Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Projects.Project?>(null);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Organisations.Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Organisations.Organisation>>([]);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Organisations.Organisation>> FindOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Organisations.Organisation>>([]);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation>> ListProjectInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation>>([]);

        public Task<BuildZync.Domain.Modules.Tender.TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Tender.TenderInvitation?>(null);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation>> ListInvitationsForOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation>>([]);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Organisations.OrganisationMembership>> ListMembershipsAsync(string userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Organisations.OrganisationMembership>>([]);

        public Task<BuildZync.Application.Features.PrivateInvitations.InvitationPersistenceResult> InsertRoundAsync(BuildZync.Domain.Modules.Tender.TenderRound round, IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation> invitations, CancellationToken cancellationToken) =>
            Task.FromResult(BuildZync.Application.Features.PrivateInvitations.InvitationPersistenceResult.NotStored);

        public Task<BuildZync.Domain.Modules.Tender.TenderInvitationDocument?> FindDocumentAsync(string documentId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Tender.TenderInvitationDocument?>(null);

        public Task<bool> CommitResponseAsync(BuildZync.Domain.Modules.Tender.TenderInvitation updated, string expectedStatus, CancellationToken cancellationToken) =>
            Task.FromResult(false);
    }

    private sealed class EmptyComparisonStore : BuildZync.Application.Features.OwnerQuoteComparison.IOwnerQuoteComparisonStore
    {
        public Task<BuildZync.Domain.Modules.Projects.Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Projects.Project?>(null);

        public Task<BuildZync.Domain.Modules.Tender.Quotation?> FindQuotationAsync(string quotationId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Tender.Quotation?>(null);

        public Task<BuildZync.Domain.Modules.Tender.TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Tender.TenderInvitation?>(null);

        public Task<BuildZync.Domain.Modules.Tender.TenderRound?> FindRoundAsync(string roundId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Tender.TenderRound?>(null);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation>> ListInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Tender.TenderInvitation>>([]);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Tender.Quotation>> ListQuotationsAsync(IReadOnlyCollection<string> invitationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Tender.Quotation>>([]);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Tender.QuotationLineItem>> ListLinesAsync(IReadOnlyCollection<string> quotationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Tender.QuotationLineItem>>([]);

        public Task<IReadOnlyList<BuildZync.Domain.Modules.Organisations.Organisation>> ListOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<BuildZync.Domain.Modules.Organisations.Organisation>>([]);
    }

    private sealed class FixedClock : IInvitationClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.Parse("2026-11-26T08:00:00Z");
    }

    private sealed class AcceptMemory : IPrivateInvitationStore
    {
        private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-26T08:00:00Z");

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

        public Task<BuildZync.Domain.Modules.Projects.Project?> FindProjectAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<BuildZync.Domain.Modules.Projects.Project?>(null);

        public Task<IReadOnlyList<Organisation>> ListVerifiedOrganisationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>([]);

        public Task<IReadOnlyList<Organisation>> FindOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Organisation>>([]);

        public Task<IReadOnlyList<TenderInvitation>> ListProjectInvitationsAsync(string projectId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TenderInvitation>>([]);

        public Task<TenderInvitation?> FindInvitationAsync(string invitationId, CancellationToken cancellationToken) =>
            Task.FromResult(string.Equals(invitationId, Invitation.Id, StringComparison.Ordinal) ? Invitation : null);

        public Task<IReadOnlyList<TenderInvitation>> ListInvitationsForOrganisationsAsync(IReadOnlyCollection<string> organisationIds, CancellationToken cancellationToken) =>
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

        public Task<InvitationPersistenceResult> InsertRoundAsync(TenderRound round, IReadOnlyList<TenderInvitation> invitations, CancellationToken cancellationToken) =>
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

    private sealed class OneShotBodyStream(byte[] payload) : Stream
    {
        private bool sent;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (sent || payload.Length == 0 || buffer.Length == 0)
            {
                return 0;
            }

            sent = true;
            buffer[0] = payload[0];
            return 1;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
