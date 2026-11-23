using BuildZync.Domain.Modules.PlanningQuality.Wbs;

namespace BuildZync.Domain.Tests;

/// <summary>M4-01 — Auth-independent WBS hierarchy + dependency unit tests (Dev4 unblock).</summary>
public class WbsHierarchyValidatorTests
{
    private static readonly Guid ProjectA = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid ProjectB = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private static readonly Guid Wp1 = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa1");
    private static readonly Guid Wp2 = Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaa2");
    private static readonly Guid Ms1 = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbb1");
    private static readonly Guid Ms2 = Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbb2");
    private static readonly Guid Task1 = Guid.Parse("cccccccc-cccc-4ccc-8ccc-ccccccccccc1");
    private static readonly Guid Task2 = Guid.Parse("cccccccc-cccc-4ccc-8ccc-ccccccccccc2");
    private static readonly Guid Task3 = Guid.Parse("cccccccc-cccc-4ccc-8ccc-ccccccccccc3");

    [Fact]
    public void Valid_Hierarchy_And_Acyclic_Dependencies_Pass()
    {
        var (packages, milestones, tasks) = BuildValidTree();
        var dependencies = new[]
        {
            Dep(Task2, Task1),
            Dep(Task3, Task2)
        };

        var result = WbsHierarchyValidator.ValidateAll(ProjectA, packages, milestones, tasks, dependencies);

        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void CrossProject_WorkPackage_Is_Rejected()
    {
        var packages = new[]
        {
            new WorkPackage(Wp1, ProjectA, "WP-01", "Substructure", 1),
            new WorkPackage(Wp2, ProjectB, "WP-99", "Other project", 1)
        };

        var result = WbsHierarchyValidator.ValidateHierarchy(ProjectA, packages, [], []);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.CrossProjectRelationship);
    }

    [Fact]
    public void Milestone_With_Missing_WorkPackage_Is_InvalidParent()
    {
        var packages = new[] { new WorkPackage(Wp1, ProjectA, "WP-01", "Substructure", 1) };
        var milestones = new[]
        {
            new Milestone(Ms1, ProjectA, Guid.NewGuid(), "Orphan milestone", 1)
        };

        var result = WbsHierarchyValidator.ValidateHierarchy(ProjectA, packages, milestones, []);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.ParentNotFound);
    }

    [Fact]
    public void Milestone_Linked_To_Other_Project_Package_Is_Rejected()
    {
        var packages = new[]
        {
            new WorkPackage(Wp1, ProjectA, "WP-01", "Substructure", 1),
            new WorkPackage(Wp2, ProjectB, "WP-02", "Foreign", 1)
        };
        // Foreign package is filtered from ProjectA index → ParentNotFound for ProjectA validation,
        // and CrossProject for the foreign package itself.
        var milestones = new[]
        {
            new Milestone(Ms1, ProjectA, Wp2, "Cross package", 1)
        };

        var result = WbsHierarchyValidator.ValidateHierarchy(ProjectA, packages, milestones, []);

        Assert.False(result.IsValid);
        Assert.Contains(
            result.Errors,
            e => e.Code is WbsValidationErrorCode.ParentNotFound
                or WbsValidationErrorCode.CrossProjectRelationship
                or WbsValidationErrorCode.InvalidParentLink);
    }

    [Fact]
    public void Task_WorkPackage_Must_Match_Milestone_Package()
    {
        var packages = new[]
        {
            new WorkPackage(Wp1, ProjectA, "WP-01", "Substructure", 1),
            new WorkPackage(Wp2, ProjectA, "WP-02", "Superstructure", 2)
        };
        var milestones = new[]
        {
            new Milestone(Ms1, ProjectA, Wp1, "Ground slab", 1)
        };
        var tasks = new[]
        {
            new ProjectTask(Task1, ProjectA, Wp2, Ms1, "TSK-01", "Mismatched package")
        };

        var result = WbsHierarchyValidator.ValidateHierarchy(ProjectA, packages, milestones, tasks);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.WorkPackageMismatch);
    }

    [Fact]
    public void Task_Missing_Milestone_Is_InvalidParent()
    {
        var packages = new[] { new WorkPackage(Wp1, ProjectA, "WP-01", "Substructure", 1) };
        var tasks = new[]
        {
            new ProjectTask(Task1, ProjectA, Wp1, Guid.NewGuid(), "TSK-01", "Orphan task")
        };

        var result = WbsHierarchyValidator.ValidateHierarchy(ProjectA, packages, [], tasks);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.ParentNotFound);
    }

    [Fact]
    public void Duplicate_And_Negative_Ordering_Are_Rejected()
    {
        var packages = new[]
        {
            new WorkPackage(Wp1, ProjectA, "WP-01", "A", 1),
            new WorkPackage(Wp2, ProjectA, "WP-02", "B", 1)
        };
        var milestones = new[]
        {
            new Milestone(Ms1, ProjectA, Wp1, "M1", -1),
            new Milestone(Ms2, ProjectA, Wp1, "M2", -1)
        };

        var result = WbsHierarchyValidator.ValidateHierarchy(ProjectA, packages, milestones, []);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.DuplicateOrder);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.NegativeOrder);
    }

    [Fact]
    public void Self_Dependency_Is_Rejected()
    {
        var (_, _, tasks) = BuildValidTree();
        var dependencies = new[]
        {
            new TaskDependency(Guid.NewGuid(), ProjectA, Task1, Task1)
        };

        var result = WbsHierarchyValidator.ValidateDependencies(ProjectA, tasks, dependencies);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.SelfDependency);
    }

    [Fact]
    public void CrossProject_Dependency_Is_Rejected()
    {
        var (_, _, tasksA) = BuildValidTree();
        var foreignTask = new ProjectTask(
            Guid.Parse("dddddddd-dddd-4ddd-8ddd-ddddddddddd1"),
            ProjectB,
            Wp1,
            Ms1,
            "TSK-X",
            "Foreign");
        var dependencies = new[]
        {
            new TaskDependency(Guid.NewGuid(), ProjectA, Task1, foreignTask.Id)
        };

        var result = WbsHierarchyValidator.ValidateDependencies(
            ProjectA,
            [.. tasksA, foreignTask],
            dependencies);

        Assert.False(result.IsValid);
        Assert.Contains(
            result.Errors,
            e => e.Code is WbsValidationErrorCode.TaskNotFound
                or WbsValidationErrorCode.CrossProjectRelationship);
    }

    [Fact]
    public void Dependency_Cycle_Is_Rejected()
    {
        var (_, _, tasks) = BuildValidTree();
        var dependencies = new[]
        {
            Dep(Task1, Task2),
            Dep(Task2, Task3),
            Dep(Task3, Task1)
        };

        var result = WbsHierarchyValidator.ValidateDependencies(ProjectA, tasks, dependencies);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.DependencyCycle);
    }

    [Fact]
    public void CanAddDependency_Rejects_Edge_That_Would_Create_Cycle()
    {
        var (_, _, tasks) = BuildValidTree();
        var existing = new[]
        {
            Dep(Task2, Task1),
            Dep(Task3, Task2)
        };
        var closing = Dep(Task1, Task3);

        var result = WbsHierarchyValidator.CanAddDependency(ProjectA, tasks, existing, closing);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.DependencyCycle);
    }

    [Fact]
    public void Duplicate_Dependency_Pair_Is_Rejected()
    {
        var (_, _, tasks) = BuildValidTree();
        var dependencies = new[]
        {
            Dep(Task2, Task1),
            Dep(Task2, Task1)
        };

        var result = WbsHierarchyValidator.ValidateDependencies(ProjectA, tasks, dependencies);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == WbsValidationErrorCode.DuplicateDependency);
    }

    private static (WorkPackage[] Packages, Milestone[] Milestones, ProjectTask[] Tasks) BuildValidTree()
    {
        var packages = new[]
        {
            new WorkPackage(Wp1, ProjectA, "WP-01", "Substructure", 1),
            new WorkPackage(Wp2, ProjectA, "WP-02", "Superstructure", 2)
        };
        var milestones = new[]
        {
            new Milestone(Ms1, ProjectA, Wp1, "Ground floor slab", 1),
            new Milestone(Ms2, ProjectA, Wp2, "First floor columns", 1)
        };
        var tasks = new[]
        {
            new ProjectTask(Task1, ProjectA, Wp1, Ms1, "TSK-01", "Excavate"),
            new ProjectTask(Task2, ProjectA, Wp1, Ms1, "TSK-02", "Formwork"),
            new ProjectTask(Task3, ProjectA, Wp2, Ms2, "TSK-03", "Column rebar")
        };
        return (packages, milestones, tasks);
    }

    private static TaskDependency Dep(Guid taskId, Guid dependsOn) =>
        new(Guid.NewGuid(), ProjectA, taskId, dependsOn, TaskDependencyType.FinishStart);
}
