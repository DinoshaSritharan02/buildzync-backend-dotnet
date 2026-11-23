using BuildZync.Application.Abstractions;
using BuildZync.Application.Features.AdminGovernance;
using BuildZync.Application.TestSupport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace BuildZync.Application.DependencyInjection;

/// <summary>
/// Dev2 M0 composition helpers. Production hosts register governance policy only;
/// synthetic fixtures require an explicit non-production flag.
/// </summary>
public static class Dev2ModuleServiceCollectionExtensions
{
    public static IServiceCollection AddDev2ActiveAndAdminSkeletons(this IServiceCollection services)
    {
        services.AddSingleton<AdminMetadataProjectionPolicy>();
        services.AddSingleton<AdminAnnouncementProjectionPolicy>();
        services.AddSingleton<AdminSettingsProjectionPolicy>();
        services.AddSingleton<AdminUserOrgProjectionPolicy>();
        return services;
    }

    /// <summary>
    /// Registers fake Active Project read client for tests / local mocks only.
    /// </summary>
    public static IServiceCollection AddDev2SyntheticActiveFixtures(
        this IServiceCollection services,
        IHostEnvironment environment,
        bool enableSyntheticFixtures)
    {
        SyntheticFixtureEnvironment.EnsureAllowed(environment, enableSyntheticFixtures);

        if (SyntheticFixtureEnvironment.IsAllowed(environment, enableSyntheticFixtures))
        {
            services.AddSingleton<IActiveProjectReadClient, FakeActiveProjectReadClient>();
        }

        return services;
    }
}
