using BuildZync.Domain.Modules.Execution;
using BuildZync.Domain.Modules.Organisations;
using BuildZync.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace BuildZync.IntegrationTests;

/// <summary>
/// Reads the compiled EF model only. It does not open a connection, migrate, or invent a WBS delta.
/// </summary>
[Trait("Stakeholder", "Governance")]
public sealed class M4SchemaGovernanceTests
{
    [Fact]
    public void Current_wbs_model_is_the_baseline_and_has_no_cross_project_constraints()
    {
        var options = new DbContextOptionsBuilder<BuildZyncDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=9;Database=m4_schema_model_only;Username=model;Password=unused", npgsql => npgsql.UseVector())
            .Options;
        using var db = new BuildZyncDbContext(options);
        var model = db.GetService<IDesignTimeModel>().Model;

        var tables = model.GetEntityTypes()
            .Select(entity => entity.GetTableName())
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("projects", tables);
        Assert.Contains("work_packages", tables);
        Assert.Contains("milestones", tables);
        Assert.Contains("project_tasks", tables);
        Assert.Contains("task_dependencies", tables);
        Assert.Contains("staff_assignments", tables);
        Assert.Contains("milestone_snapshots", tables);
        Assert.DoesNotContain("blocks", tables);
        Assert.DoesNotContain("floors", tables);
        Assert.DoesNotContain("phases", tables);

        var task = model.FindEntityType(typeof(ProjectTask))!;
        Assert.Null(task.FindProperty("ParentTaskId"));
        Assert.All(task.GetForeignKeys(), foreignKey => Assert.Equal(DeleteBehavior.NoAction, foreignKey.DeleteBehavior));
        Assert.DoesNotContain(task.GetForeignKeys(), foreignKey => foreignKey.Properties.Count > 1);
        Assert.Empty(task.GetCheckConstraints());
        Assert.DoesNotContain(
            task.GetIndexes(),
            index => index.IsUnique && index.Properties.Any(property => property.Name == "TaskCode"));

        var dependency = model.FindEntityType(typeof(TaskDependency))!;
        Assert.Contains(dependency.GetCheckConstraints(), check => check.Name == "ck_task_dependency_not_self");
        Assert.Contains(
            dependency.GetIndexes(),
            index => index.IsUnique
                && index.Properties.Select(property => property.Name).Order(StringComparer.Ordinal).SequenceEqual(["DependsOnTaskId", "TaskId"]));
        Assert.DoesNotContain(dependency.GetForeignKeys(), foreignKey => foreignKey.Properties.Count > 1);

        var package = model.FindEntityType(typeof(WorkPackage))!;
        Assert.Empty(package.GetCheckConstraints());
        Assert.DoesNotContain(package.GetIndexes(), index => index.IsUnique);

        var staff = model.FindEntityType(typeof(StaffAssignment))!;
        Assert.Empty(staff.GetCheckConstraints());
        Assert.DoesNotContain(staff.GetIndexes(), index => index.IsUnique);
        Assert.NotNull(staff.FindProperty("RevokedAt"));
        Assert.NotNull(staff.FindProperty("IsActive"));

        var workforce = model.GetEntityTypes().Single(entity => entity.GetTableName() == "workforce_members");
        Assert.NotNull(workforce.FindProperty("DailyWageMinorUnits"));
    }
}
