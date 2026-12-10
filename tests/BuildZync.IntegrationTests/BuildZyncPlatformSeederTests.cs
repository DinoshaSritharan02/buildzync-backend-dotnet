using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BuildZync.IntegrationTests;

public sealed class BuildZyncPlatformSeederTests
{
    private static readonly DateTimeOffset ExistingSeedTime = new(2026, 10, 1, 8, 0, 0, TimeSpan.Zero);

    private sealed class ForeignKeyEnforcingInterceptor(Func<BuildZyncDbContext> createReaderContext)
        : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (eventData.Context is not null)
            {
                ValidateForeignKeys(eventData.Context);
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        public override InterceptionResult<int> SavingChanges(
            DbContextEventData eventData,
            InterceptionResult<int> result)
        {
            if (eventData.Context is not null)
            {
                ValidateForeignKeys(eventData.Context);
            }

            return base.SavingChanges(eventData, result);
        }

        private void ValidateForeignKeys(DbContext context)
        {
            var pendingEntries = context.ChangeTracker.Entries()
                .Where(e => e.State is EntityState.Added or EntityState.Modified)
                .ToList();

            if (pendingEntries.Count == 0)
            {
                return;
            }

            using var committedSnapshot = createReaderContext();
            foreach (var entry in pendingEntries)
            {
                foreach (var foreignKey in entry.Metadata.GetForeignKeys())
                {
                    var fkValues = foreignKey.Properties
                        .Select(property => entry.Property(property.Name).CurrentValue)
                        .ToArray();

                    if (fkValues.Any(value => value is null))
                    {
                        if (foreignKey.IsRequired)
                        {
                            throw new DbUpdateException(
                                $"23502: null value in required foreign key '{foreignKey.GetConstraintName() ?? entry.Metadata.GetTableName()}'.");
                        }

                        continue;
                    }

                    if (foreignKey.PrincipalKey.IsPrimaryKey())
                    {
                        var existingPrincipal = committedSnapshot.Find(foreignKey.PrincipalEntityType.ClrType, fkValues);
                        if (existingPrincipal is null)
                        {
                            var constraintName = foreignKey.GetConstraintName()
                                ?? $"FK_{entry.Metadata.GetTableName()}_{foreignKey.PrincipalEntityType.GetTableName()}";
                            throw new DbUpdateException(
                                $"23503: insert or update on table \"{entry.Metadata.GetTableName()}\" violates foreign key constraint \"{constraintName}\".");
                        }
                    }
                }
            }
        }
    }

    private static (DbContextOptions<BuildZyncDbContext> Options, Pbkdf2ContractorPasswordHasher Hasher) CreateTestContextSetup(
        string databaseName)
    {
        DbContextOptions<BuildZyncDbContext> BuildReaderOptions() =>
            new DbContextOptionsBuilder<BuildZyncDbContext>()
                .UseInMemoryDatabase(databaseName)
                .Options;

        var interceptor = new ForeignKeyEnforcingInterceptor(() => new BuildZyncDbContext(BuildReaderOptions()));
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase(databaseName)
            .AddInterceptors(interceptor)
            .Options;

        return (options, new Pbkdf2ContractorPasswordHasher());
    }

    [Fact]
    public async Task SeedDatabaseAsync_fresh_database_enforces_foreign_keys_and_links_user_organisations()
    {
        var dbName = $"seeder-fresh-{Guid.NewGuid():N}";
        var (options, hasher) = CreateTestContextSetup(dbName);

        await using var db = new BuildZyncDbContext(options);
        await BuildZyncPlatformSeeder.SeedDatabaseAsync(db, hasher);

        var users = await db.Users.AsNoTracking().ToListAsync();
        var organisations = await db.Organisations.AsNoTracking().ToListAsync();

        Assert.Equal(21, users.Count);
        Assert.Equal(10, organisations.Count);

        var orgIds = organisations.Select(o => o.Id).ToHashSet(StringComparer.Ordinal);
        var userIds = users.Select(u => u.Id).ToHashSet(StringComparer.Ordinal);

        Assert.All(organisations, org => Assert.Contains(org.OwnerPmUserId, userIds));

        var orgBoundUsers = users
            .Where(u => u.AccountCategory is AccountCategories.ContractorPm or AccountCategories.SiteSupervisor)
            .ToList();
        Assert.Equal(14, orgBoundUsers.Count);
        Assert.All(orgBoundUsers, u =>
        {
            Assert.False(string.IsNullOrWhiteSpace(u.OrganisationId));
            Assert.Contains(u.OrganisationId!, orgIds);
        });

        var nonOrgUsers = users
            .Where(u => u.AccountCategory is AccountCategories.PlatformAdmin or AccountCategories.ProjectOwner)
            .ToList();
        Assert.Equal(7, nonOrgUsers.Count);
        Assert.All(nonOrgUsers, u => Assert.Null(u.OrganisationId));
    }

    [Fact]
    public async Task SeedDatabaseAsync_is_idempotent_when_executed_multiple_times()
    {
        var dbName = $"seeder-idempotent-{Guid.NewGuid():N}";
        var (options, hasher) = CreateTestContextSetup(dbName);

        await using (var firstRun = new BuildZyncDbContext(options))
        {
            await BuildZyncPlatformSeeder.SeedDatabaseAsync(firstRun, hasher);
        }

        await using (var secondRun = new BuildZyncDbContext(options))
        {
            await BuildZyncPlatformSeeder.SeedDatabaseAsync(secondRun, hasher);

            Assert.Equal(21, await secondRun.Users.CountAsync());
            Assert.Equal(10, await secondRun.Organisations.CountAsync());
            Assert.Equal(12, await secondRun.Projects.CountAsync());
            Assert.Equal(13, await secondRun.Set<OrganisationMembership>().CountAsync());
        }
    }

    [Fact]
    public async Task SeedDatabaseAsync_partially_seeded_users_without_organisations_completes_and_links_organisations()
    {
        var dbName = $"seeder-partial-users-{Guid.NewGuid():N}";
        var (options, hasher) = CreateTestContextSetup(dbName);

        await using (var setupDb = new BuildZyncDbContext(options))
        {
            setupDb.Users.AddRange(
                new User
                {
                    Id = "usr_pm_crest_01",
                    FullName = "Kamal Perera",
                    Email = "kamal@lankacrest.lk",
                    Phone = "+94 11 258 9101",
                    PasswordHash = hasher.HashPassword("Existing#Pass1"),
                    AccountCategory = AccountCategories.ContractorPm,
                    AccountState = AccountStates.Active,
                    OrganisationId = null,
                    PreferredLocale = "en",
                    RegisteredAt = ExistingSeedTime,
                    TokenVersion = 1
                },
                new User
                {
                    Id = "usr_sup_sunil_01",
                    FullName = "Sunil Silva",
                    Email = "sunil.sup@lankacrest.lk",
                    Phone = "+94 77 411 2201",
                    PasswordHash = hasher.HashPassword("Existing#Pass2"),
                    AccountCategory = AccountCategories.SiteSupervisor,
                    AccountState = AccountStates.Active,
                    OrganisationId = null,
                    PreferredLocale = "en",
                    RegisteredAt = ExistingSeedTime,
                    TokenVersion = 1
                });
            await setupDb.SaveChangesAsync();
        }

        await using (var seedDb = new BuildZyncDbContext(options))
        {
            await BuildZyncPlatformSeeder.SeedDatabaseAsync(seedDb, hasher);

            Assert.Equal(21, await seedDb.Users.CountAsync());
            Assert.Equal(10, await seedDb.Organisations.CountAsync());

            var pm = await seedDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_pm_crest_01");
            var sup = await seedDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_sup_sunil_01");
            Assert.Equal("org_lanka_crest_01", pm.OrganisationId);
            Assert.Equal("org_lanka_crest_01", sup.OrganisationId);
        }
    }

    [Fact]
    public async Task SeedDatabaseAsync_partially_seeded_users_and_organisations_preserves_existing_records_and_fills_gaps()
    {
        var dbName = $"seeder-partial-orgs-{Guid.NewGuid():N}";
        var (options, hasher) = CreateTestContextSetup(dbName);

        await using (var setupDb = new BuildZyncDbContext(options))
        {
            setupDb.Users.Add(new User
            {
                Id = "usr_pm_crest_01",
                FullName = "Custom Existing PM Name",
                Email = "kamal@lankacrest.lk",
                Phone = "+94 11 258 9101",
                PasswordHash = hasher.HashPassword("Custom#Pass1"),
                AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active,
                OrganisationId = null,
                PreferredLocale = "en",
                RegisteredAt = ExistingSeedTime,
                TokenVersion = 1
            });
            await setupDb.SaveChangesAsync();

            setupDb.Organisations.Add(new Organisation
            {
                Id = "org_lanka_crest_01",
                OwnerPmUserId = "usr_pm_crest_01",
                LegalName = "Existing Crest Legal Name",
                TradingName = "Existing Crest",
                BusinessRegNo = "PV 104829",
                CidaGrade = "C2",
                LocationSummary = "Colombo 07",
                HeadOfficeAddress = "45 Ward Place, Colombo 07",
                ServiceCategories = ["Residential"],
                ServiceDistricts = ["Colombo"],
                VerificationState = "Verified",
                CreatedAt = ExistingSeedTime
            });
            await setupDb.SaveChangesAsync();

            var existingPm = await setupDb.Users.SingleAsync(u => u.Id == "usr_pm_crest_01");
            existingPm.OrganisationId = "org_lanka_crest_01";
            await setupDb.SaveChangesAsync();
        }

        await using (var seedDb = new BuildZyncDbContext(options))
        {
            await BuildZyncPlatformSeeder.SeedDatabaseAsync(seedDb, hasher);

            Assert.Equal(21, await seedDb.Users.CountAsync());
            Assert.Equal(10, await seedDb.Organisations.CountAsync());

            var preservedPm = await seedDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_pm_crest_01");
            var preservedOrg = await seedDb.Organisations.AsNoTracking().SingleAsync(o => o.Id == "org_lanka_crest_01");
            var newlySeededSupervisor = await seedDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_sup_sunil_01");
            var newlySeededOtherPm = await seedDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_pm_serendib_02");

            Assert.Equal("Custom Existing PM Name", preservedPm.FullName);
            Assert.Equal("org_lanka_crest_01", preservedPm.OrganisationId);
            Assert.Equal("Existing Crest Legal Name", preservedOrg.LegalName);
            Assert.Equal("org_lanka_crest_01", newlySeededSupervisor.OrganisationId);
            Assert.Equal("org_serendib_villas_02", newlySeededOtherPm.OrganisationId);
        }
    }

    [Fact]
    public async Task SeedDatabaseAsync_preserves_existing_non_null_user_organisation_assignment()
    {
        var dbName = $"seeder-preserve-org-{Guid.NewGuid():N}";
        var (options, hasher) = CreateTestContextSetup(dbName);

        await using (var setupDb = new BuildZyncDbContext(options))
        {
            setupDb.Users.Add(new User
            {
                Id = "usr_pm_serendib_02",
                FullName = "Ruwan Bandara",
                Email = "ruwan@serendibvillas.lk",
                Phone = "+94 81 223 4455",
                AccountCategory = AccountCategories.ContractorPm,
                AccountState = AccountStates.Active,
                RegisteredAt = ExistingSeedTime,
                TokenVersion = 1
            });
            await setupDb.SaveChangesAsync();

            setupDb.Organisations.Add(new Organisation
            {
                Id = "org_custom_existing",
                OwnerPmUserId = "usr_pm_serendib_02",
                LegalName = "Custom Existing Builders",
                TradingName = "Custom Existing",
                BusinessRegNo = "PV 999999",
                CidaGrade = "C1",
                LocationSummary = "Colombo",
                HeadOfficeAddress = "10 Custom Road",
                ServiceCategories = ["Commercial"],
                ServiceDistricts = ["Colombo"],
                VerificationState = "Verified",
                CreatedAt = ExistingSeedTime
            });
            await setupDb.SaveChangesAsync();

            var pm = await setupDb.Users.SingleAsync(u => u.Id == "usr_pm_serendib_02");
            pm.OrganisationId = "org_custom_existing";
            await setupDb.SaveChangesAsync();
        }

        await using (var seedDb = new BuildZyncDbContext(options))
        {
            await BuildZyncPlatformSeeder.SeedDatabaseAsync(seedDb, hasher);

            var pm = await seedDb.Users.AsNoTracking().SingleAsync(u => u.Id == "usr_pm_serendib_02");
            Assert.Equal("org_custom_existing", pm.OrganisationId);
        }
    }
}
