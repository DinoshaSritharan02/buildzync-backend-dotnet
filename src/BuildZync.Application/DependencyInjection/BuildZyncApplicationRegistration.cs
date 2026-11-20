using BuildZync.Application.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace BuildZync.Application.DependencyInjection;

public static class BuildZyncApplicationRegistration
{
    public static IServiceCollection AddBuildZyncApplication(this IServiceCollection services)
    {
        if (services.Any(descriptor => descriptor.ServiceType == typeof(IPermissionHook)))
        {
            throw new InvalidOperationException("BuildZync application services are already registered.");
        }

        services.AddSingleton<IGoogleOidcClient, UnconfiguredGoogleOidcClient>();
        services.AddSingleton<IAdminMfaVerifier, UnconfiguredAdminMfaVerifier>();
        services.AddSingleton<IBuildZyncSessionBoundary, UnconfiguredSessionBoundary>();
        services.AddSingleton<IPermissionHook, DenyByDefaultPermissionHook>();
        return services;
    }
}
