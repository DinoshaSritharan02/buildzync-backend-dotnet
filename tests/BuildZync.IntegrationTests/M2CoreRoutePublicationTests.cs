using BuildZync.Api.Endpoints.Tender;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;

namespace BuildZync.IntegrationTests;

public sealed class M2CoreRoutePublicationTests
{
    [Fact]
    public void Core_tender_routes_are_not_published()
    {
        Assert.False(M2CoreEndpoints.RoutesPublished);
        Assert.Throws<InvalidOperationException>(() => M2CoreEndpoints.MapM2CoreEndpoints(new StubEndpoints()));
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
