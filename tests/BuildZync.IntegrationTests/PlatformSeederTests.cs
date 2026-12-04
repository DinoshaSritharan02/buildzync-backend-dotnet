using BuildZync.Domain.Modules.Administration;
using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Domain.Modules.Procurement;
using BuildZync.Domain.Modules.Projects;
using BuildZync.Domain.Modules.ReferenceData;
using BuildZync.Domain.Modules.Tender;
using BuildZync.Domain.Modules.Workforce;
using BuildZync.Infrastructure.Identity;
using BuildZync.Infrastructure.Persistence;
using BuildZync.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Verifies that BuildZyncPlatformSeeder populates realistic Sri Lankan construction
/// seed records across core domain tables and executes idempotently when re-run.
/// </summary>
public sealed class PlatformSeederTests
{
    [Fact]
    public async Task SeedDatabaseAsync_populates_comprehensive_dataset_and_is_idempotent()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseInMemoryDatabase($"buildzync_seeder_test_{Guid.NewGuid():N}")
            .Options;

        await using var db = new BuildZyncDbContext(options);
        var hasher = new Pbkdf2ContractorPasswordHasher();

        await BuildZyncPlatformSeeder.SeedDatabaseAsync(db, hasher);

        var categoryCount = await db.Set<ServiceCategory>().CountAsync();
        var userCount = await db.Users.CountAsync();
        var orgCount = await db.Organisations.CountAsync();
        var portfolioCount = await db.Set<OrganisationPortfolioItem>().CountAsync();
        var verificationCount = await db.Set<VerificationRequest>().CountAsync();
        var vaultCount = await db.Set<CompanyAiVault>().CountAsync();
        var projectCount = await db.Projects.CountAsync();
        var quotationCount = await db.Set<Quotation>().CountAsync();
        var agreementCount = await db.Set<Agreement>().CountAsync();
        var workforceCount = await db.Set<WorkforceMember>().CountAsync();
        var vendorCount = await db.Set<ExternalVendor>().CountAsync();
        var announcementCount = await db.Set<PlatformAnnouncement>().CountAsync();
        var notificationCount = await db.Set<Notification>().CountAsync();
        var templateCount = await db.Set<NotificationTemplate>().CountAsync();
        var auditCount = await db.Set<AuditLogEvent>().CountAsync();

        Assert.True(categoryCount >= 5);
        Assert.True(userCount >= 14);
        Assert.True(orgCount >= 10);
        Assert.True(portfolioCount >= 8);
        Assert.True(verificationCount >= 5);
        Assert.True(vaultCount >= 2);
        Assert.True(projectCount >= 12);
        Assert.True(quotationCount >= 3);
        Assert.True(agreementCount >= 2);
        Assert.True(workforceCount >= 3);
        Assert.True(vendorCount >= 2);
        Assert.True(announcementCount >= 2);
        Assert.True(notificationCount >= 3);
        Assert.True(templateCount >= 2);
        Assert.True(auditCount >= 3);

        // Verify idempotent re-execution does not duplicate records or throw.
        await BuildZyncPlatformSeeder.SeedDatabaseAsync(db, hasher);

        Assert.Equal(categoryCount, await db.Set<ServiceCategory>().CountAsync());
        Assert.Equal(userCount, await db.Users.CountAsync());
        Assert.Equal(orgCount, await db.Organisations.CountAsync());
        Assert.Equal(projectCount, await db.Projects.CountAsync());
        Assert.Equal(agreementCount, await db.Set<Agreement>().CountAsync());
        Assert.Equal(auditCount, await db.Set<AuditLogEvent>().CountAsync());
    }
}
