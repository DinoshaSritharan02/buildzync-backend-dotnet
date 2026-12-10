namespace BuildZync.Domain.Modules.PlanningQuality.Wbs;

/// <summary>
/// Auth-independent WBS hierarchy and dependency rules (M4-01).
/// Hierarchy: Project → WorkPackage (block/phase) → Milestone (floor/gate) → Task.
/// Rejects cross-project links, invalid parents, duplicate/negative ordering, self-edges, and cycles.
/// </summary>
public static class WbsHierarchyValidator
{
    public static WbsValidationResult ValidateHierarchy(
        Guid projectId,
        IReadOnlyList<WorkPackage> workPackages,
        IReadOnlyList<Milestone> milestones,
        IReadOnlyList<ProjectTask> tasks)
    {
        var errors = new List<WbsValidationError>();
        var packagesById = IndexById(workPackages, projectId, errors, "work package");
        var milestonesById = IndexById(milestones, projectId, errors, "milestone");
        _ = IndexById(tasks, projectId, errors, "task");

        ValidateWorkPackageOrdering(workPackages.Where(w => w.ProjectId == projectId), errors);
        ValidateMilestoneParentsAndOrdering(milestones, projectId, packagesById, errors);
        ValidateTaskParents(tasks, projectId, packagesById, milestonesById, errors);

        return errors.Count == 0
            ? WbsValidationResult.Success()
            : WbsValidationResult.Failure(errors);
    }

    public static WbsValidationResult ValidateDependencies(
        Guid projectId,
        IReadOnlyList<ProjectTask> tasks,
        IReadOnlyList<TaskDependency> dependencies)
    {
        var errors = new List<WbsValidationError>();
        var tasksById = tasks
            .Where(t => t.ProjectId == projectId)
            .ToDictionary(t => t.Id);

        var seenPairs = new HashSet<(Guid TaskId, Guid DependsOn)>();
        var adjacency = new Dictionary<Guid, List<Guid>>();

        foreach (var edge in dependencies)
        {
            if (edge.ProjectId != projectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.CrossProjectRelationship,
                    $"Dependency '{edge.Id}' belongs to project '{edge.ProjectId}', expected '{projectId}'."));
                continue;
            }

            if (edge.TaskId == edge.DependsOnTaskId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.SelfDependency,
                    $"Dependency '{edge.Id}' is a self-edge on task '{edge.TaskId}'."));
                continue;
            }

            if (!tasksById.TryGetValue(edge.TaskId, out var downstream))
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.TaskNotFound,
                    $"Downstream task '{edge.TaskId}' is not in project '{projectId}'."));
                continue;
            }

            if (!tasksById.TryGetValue(edge.DependsOnTaskId, out var predecessor))
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.TaskNotFound,
                    $"Predecessor task '{edge.DependsOnTaskId}' is not in project '{projectId}'."));
                continue;
            }

            if (downstream.ProjectId != projectId || predecessor.ProjectId != projectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.CrossProjectRelationship,
                    $"Dependency '{edge.Id}' spans tasks outside project '{projectId}'."));
                continue;
            }

            var pair = (edge.TaskId, edge.DependsOnTaskId);
            if (!seenPairs.Add(pair))
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.DuplicateDependency,
                    $"Duplicate dependency pair ({edge.TaskId} → {edge.DependsOnTaskId})."));
                continue;
            }

            // Edge meaning: TaskId depends on DependsOnTaskId → arrow TaskId → DependsOn for cycle walk
            // (or DependsOn must finish before TaskId). Cycle if path returns to start.
            if (!adjacency.TryGetValue(edge.TaskId, out var successors))
            {
                successors = [];
                adjacency[edge.TaskId] = successors;
            }

            successors.Add(edge.DependsOnTaskId);
        }

        if (errors.Count == 0 && HasCycle(adjacency, tasksById.Keys))
        {
            errors.Add(new WbsValidationError(
                WbsValidationErrorCode.DependencyCycle,
                $"Task dependency graph for project '{projectId}' contains a cycle."));
        }

        return errors.Count == 0
            ? WbsValidationResult.Success()
            : WbsValidationResult.Failure(errors);
    }

    /// <summary>
    /// Validates adding one dependency edge against an existing acyclic set without mutating state.
    /// </summary>
    public static WbsValidationResult CanAddDependency(
        Guid projectId,
        IReadOnlyList<ProjectTask> tasks,
        IReadOnlyList<TaskDependency> existing,
        TaskDependency candidate) =>
        ValidateDependencies(projectId, tasks, [.. existing, candidate]);

    public static WbsValidationResult ValidateAll(
        Guid projectId,
        IReadOnlyList<WorkPackage> workPackages,
        IReadOnlyList<Milestone> milestones,
        IReadOnlyList<ProjectTask> tasks,
        IReadOnlyList<TaskDependency> dependencies) =>
        ValidateHierarchy(projectId, workPackages, milestones, tasks)
            .Merge(ValidateDependencies(projectId, tasks, dependencies));

    private static Dictionary<Guid, T> IndexById<T>(
        IEnumerable<T> items,
        Guid projectId,
        List<WbsValidationError> errors,
        string label)
        where T : class
    {
        var map = new Dictionary<Guid, T>();
        foreach (var item in items)
        {
            var (id, itemProjectId) = item switch
            {
                WorkPackage w => (w.Id, w.ProjectId),
                Milestone m => (m.Id, m.ProjectId),
                ProjectTask t => (t.Id, t.ProjectId),
                _ => throw new InvalidOperationException($"Unsupported WBS node type: {typeof(T).Name}")
            };

            if (itemProjectId != projectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.CrossProjectRelationship,
                    $"{label} '{id}' belongs to project '{itemProjectId}', expected '{projectId}'."));
                continue;
            }

            map[id] = item;
        }

        return map;
    }

    private static void ValidateWorkPackageOrdering(
        IEnumerable<WorkPackage> packages,
        List<WbsValidationError> errors)
    {
        var seen = new HashSet<int>();
        foreach (var package in packages)
        {
            if (package.DisplayOrder < 0)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.NegativeOrder,
                    $"Work package '{package.Id}' has negative display_order {package.DisplayOrder}."));
            }

            if (!seen.Add(package.DisplayOrder))
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.DuplicateOrder,
                    $"Duplicate work package display_order {package.DisplayOrder} in project '{package.ProjectId}'."));
            }
        }
    }

    private static void ValidateMilestoneParentsAndOrdering(
        IReadOnlyList<Milestone> milestones,
        Guid projectId,
        IReadOnlyDictionary<Guid, WorkPackage> packagesById,
        List<WbsValidationError> errors)
    {
        var orderByPackage = new Dictionary<Guid, HashSet<int>>();

        foreach (var milestone in milestones)
        {
            if (milestone.ProjectId != projectId)
                continue;

            if (!packagesById.TryGetValue(milestone.WorkPackageId, out var package))
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.ParentNotFound,
                    $"Milestone '{milestone.Id}' references missing work package '{milestone.WorkPackageId}'."));
            }
            else if (package.ProjectId != milestone.ProjectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.CrossProjectRelationship,
                    $"Milestone '{milestone.Id}' work package is on a different project."));
            }
            else if (package.ProjectId != projectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.InvalidParentLink,
                    $"Milestone '{milestone.Id}' parent work package is outside project '{projectId}'."));
            }

            if (milestone.SequenceOrder < 0)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.NegativeOrder,
                    $"Milestone '{milestone.Id}' has negative sequence_order {milestone.SequenceOrder}."));
            }

            if (!orderByPackage.TryGetValue(milestone.WorkPackageId, out var orders))
            {
                orders = [];
                orderByPackage[milestone.WorkPackageId] = orders;
            }

            if (!orders.Add(milestone.SequenceOrder))
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.DuplicateOrder,
                    $"Duplicate milestone sequence_order {milestone.SequenceOrder} under work package '{milestone.WorkPackageId}'."));
            }
        }
    }

    private static void ValidateTaskParents(
        IReadOnlyList<ProjectTask> tasks,
        Guid projectId,
        IReadOnlyDictionary<Guid, WorkPackage> packagesById,
        IReadOnlyDictionary<Guid, Milestone> milestonesById,
        List<WbsValidationError> errors)
    {
        foreach (var task in tasks)
        {
            if (task.ProjectId != projectId)
                continue;

            packagesById.TryGetValue(task.WorkPackageId, out var package);
            milestonesById.TryGetValue(task.MilestoneId, out var milestone);

            if (package is null)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.ParentNotFound,
                    $"Task '{task.Id}' references missing work package '{task.WorkPackageId}'."));
            }

            if (milestone is null)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.ParentNotFound,
                    $"Task '{task.Id}' references missing milestone '{task.MilestoneId}'."));
                continue;
            }

            if (milestone.ProjectId != task.ProjectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.CrossProjectRelationship,
                    $"Task '{task.Id}' milestone belongs to a different project."));
            }

            if (package is not null && package.ProjectId != task.ProjectId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.CrossProjectRelationship,
                    $"Task '{task.Id}' work package belongs to a different project."));
            }

            if (milestone.WorkPackageId != task.WorkPackageId)
            {
                errors.Add(new WbsValidationError(
                    WbsValidationErrorCode.WorkPackageMismatch,
                    $"Task '{task.Id}' work package '{task.WorkPackageId}' does not match milestone '{task.MilestoneId}' package '{milestone.WorkPackageId}'."));
            }
        }
    }

    /// <summary>
    /// DFS cycle detection. Adjacency: task → list of tasks it depends on (predecessors).
    /// </summary>
    private static bool HasCycle(
        IReadOnlyDictionary<Guid, List<Guid>> adjacency,
        IEnumerable<Guid> allTaskIds)
    {
        var state = allTaskIds.ToDictionary(id => id, _ => VisitState.Unvisited);

        foreach (var taskId in state.Keys.ToList())
        {
            if (state[taskId] == VisitState.Unvisited && Dfs(taskId, adjacency, state))
                return true;
        }

        return false;
    }

    private static bool Dfs(
        Guid node,
        IReadOnlyDictionary<Guid, List<Guid>> adjacency,
        IDictionary<Guid, VisitState> state)
    {
        state[node] = VisitState.Visiting;

        if (adjacency.TryGetValue(node, out var neighbours))
        {
            foreach (var next in neighbours)
            {
                if (!state.ContainsKey(next))
                    continue;

                if (state[next] == VisitState.Visiting)
                    return true;

                if (state[next] == VisitState.Unvisited && Dfs(next, adjacency, state))
                    return true;
            }
        }

        state[node] = VisitState.Visited;
        return false;
    }

    private enum VisitState
    {
        Unvisited,
        Visiting,
        Visited
    }
}
