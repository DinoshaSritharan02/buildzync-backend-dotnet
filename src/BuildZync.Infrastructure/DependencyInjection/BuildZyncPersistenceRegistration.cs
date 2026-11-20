using BuildZync.Infrastructure.Persistence;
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
        return services;
    }
}
