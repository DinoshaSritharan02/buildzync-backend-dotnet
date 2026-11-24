using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Projects;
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(BuildZyncDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
