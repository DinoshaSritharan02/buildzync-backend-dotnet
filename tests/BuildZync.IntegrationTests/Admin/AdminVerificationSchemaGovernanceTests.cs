using BuildZync.Domain.Modules.Identity;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Reads the compiled identity model only. It does not open a connection or add an Admin database.
/// </summary>
[Trait("Stakeholder", "Admin")]
public sealed class M7SchemaGovernanceTests
{
    [Fact]
    public void Admin_identity_reuses_users_sessions_and_verification_tables()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=9;Database=m7_schema_model_only;Username=model;Password=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var tables = model.GetEntityTypes()
            .Select(entity => entity.GetTableName())
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("users", tables);
        Assert.Contains("organisations", tables);
        Assert.Contains("organisation_memberships", tables);
        Assert.Contains("verification_requests", tables);
        Assert.Contains("verification_decision_history", tables);
        Assert.Contains("auth_sessions", tables);
        Assert.Contains("auth_challenges", tables);
        Assert.DoesNotContain("admin_users", tables);
        Assert.DoesNotContain("platform_admins", tables);

        var user = model.FindEntityType(typeof(User))!;
        Assert.NotNull(user.FindProperty("AccountCategory"));
        Assert.NotNull(user.FindProperty("AccountState"));
        var organisation = model.FindEntityType(typeof(Organisation))!;
        Assert.NotNull(organisation.FindProperty("VerificationState"));
        Assert.Null(organisation.FindProperty("AccountState"));

        var session = model.FindEntityType(typeof(AuthSession))!;
        Assert.True(session.FindProperty("MfaVerifiedAt")!.IsNullable);
        Assert.NotNull(session.FindProperty("RevokedAt"));
        Assert.NotNull(session.FindProperty("UserTokenVersion"));
        Assert.Contains(session.GetCheckConstraints(), check => check.Name == "ck_auth_sessions_idle_expiry_within_family");

        var challenge = model.FindEntityType(typeof(AuthChallenge))!;
        Assert.True(challenge.FindProperty("ConsumedAt")!.IsNullable);
        Assert.NotNull(challenge.FindProperty("SecretHash"));

        var history = model.GetEntityTypes().Single(entity => entity.GetTableName() == "verification_decision_history");
        Assert.NotNull(history.FindProperty("ActorAdminUserId"));
        Assert.NotNull(history.FindProperty("Reason"));
        Assert.NotNull(history.FindProperty("DecidedAt"));
        Assert.DoesNotContain(history.GetIndexes(), index => index.IsUnique);
    }
}
