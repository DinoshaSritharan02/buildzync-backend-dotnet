using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.Infrastructure.Persistence;

public class BuildZyncDbContext : DbContext
{
    public BuildZyncDbContext(DbContextOptions<BuildZyncDbContext> options)
        : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();

    public DbSet<Organisation> Organisations => Set<Organisation>();

    public DbSet<Project> Projects => Set<Project>();

    public DbSet<OidcLoginAttemptEntity> OidcLoginAttempts => Set<OidcLoginAttemptEntity>();

    public DbSet<CompanyAiDocChunk> CompanyAiDocChunks => Set<CompanyAiDocChunk>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var isNpgsql = Database.ProviderName?.Contains("Npgsql", StringComparison.OrdinalIgnoreCase) == true;
        if (isNpgsql)
        {
            modelBuilder.HasPostgresExtension("vector");
        }

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BuildZyncDbContext).Assembly);
        CompanyAiDocChunkConfiguration.ConfigureVectorColumn(modelBuilder.Entity<CompanyAiDocChunk>(), isNpgsql);
        base.OnModelCreating(modelBuilder);
    }
}
