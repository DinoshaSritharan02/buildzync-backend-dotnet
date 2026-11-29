using BuildZync.Api.Endpoints.Tender;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace BuildZync.IntegrationTests;

[Trait("Stakeholder", "Governance")]
public sealed class M2CoreRoutePublicationTests
{
    [Fact]
    public void Core_tender_routes_are_published()
    {
        var endpoints = new StubEndpoints();
        Assert.True(M2CoreEndpoints.RoutesPublished);
        Assert.True(M2ApprovedEndpointMap.MountedOnHost);
        M2CoreEndpoints.MapM2CoreEndpoints(endpoints);
        M2ApprovedEndpointMap.MapApprovedM2Handlers(endpoints);
        Assert.NotEmpty(endpoints.DataSources);
    }

    private sealed class StubEndpoints : IEndpointRouteBuilder
    {
        public IApplicationBuilder CreateApplicationBuilder() => throw new NotSupportedException();

        public ICollection<EndpointDataSource> DataSources { get; } = [];

        public IServiceProvider ServiceProvider { get; } = new StubServices();
    }

    private sealed class StubServices : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }
}
