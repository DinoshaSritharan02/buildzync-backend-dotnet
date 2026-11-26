using BuildZync.Infrastructure.Persistence;
using BuildZync.Application.Identity.Sessions;
using BuildZync.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Infrastructure.DependencyInjection;

public static class BuildZyncPersistenceRegistration
{
    public static IServiceCollection AddBuildZyncPersistence(this IServiceCollection services, string connectionString)
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(BuildZyncDbContext)))
        {
            throw new InvalidOperationException("BuildZync persistence is already registered.");
        }

        services.AddDbContext<BuildZyncDbContext>(options => options.UseNpgsql(connectionString));
        services.AddScoped<IRefreshSessionWorkspace, EfRefreshSessionWorkspace>();
        services.AddScoped<ISessionManagementWorkspace, EfSessionManagementWorkspace>();
        services.AddScoped<ISessionFamilyWorkspace, EfSessionFamilyWorkspace>();
        services.AddScoped<IActiveSessionStateResolver, EfActiveSessionStateResolver>();
        services.AddScoped<ISessionIssuanceGate, ProductionSessionIssuanceGate>();
        services.AddScoped<ITrustedSessionCreationService, EfTrustedSessionCreationService>();
        return services;
    }
}
