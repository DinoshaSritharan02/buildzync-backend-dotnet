using System.Security.Claims;
using System.Text.Json;
using BuildZync.Api.Endpoints.Tender;
using BuildZync.Application.Features.TenderApi;
using BuildZync.Application.Identity;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Contracts.Modules.Tender.Proposed;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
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
    public void Prepared_route_table_authorizes_protected_operations_and_leaves_the_directory_public()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseSetting("urls", "http://127.0.0.1:0");
        var app = builder.Build();
        M2ApprovedEndpointMap.Register(app);

        var routes = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .Select(endpoint => endpoint as RouteEndpoint)
            .Where(endpoint => endpoint is not null)
            .ToArray();
        Assert.Equal(7, routes.Length);
        Assert.Contains(routes, route => route!.RoutePattern.RawText == "/v1/public/contractors" && !route.Metadata.OfType<IAuthorizeData>().Any());
        Assert.Equal(6, routes.Count(route => route!.Metadata.OfType<IAuthorizeData>().Any()));
        Assert.Contains(routes, route => route!.RoutePattern.RawText == "POST /v1/owner/projects" || route.RoutePattern.RawText == "/v1/owner/projects");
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

    [Fact(Skip = "The M1 session bearer is not mounted. Execute this after AddBuildZyncJwtBearerAuthentication, UseAuthentication, and a managed signing-key provider are registered, then mount M2ApprovedEndpointMap.Register. This skip is not a pass.")]
    public void Live_bearer_denies_a_foreign_owner_and_a_non_member_contractor()
    {
        Assert.False(SessionProductionGate.IssuanceApproved);
        Assert.False(M2CoreEndpoints.RoutesPublished);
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
}
