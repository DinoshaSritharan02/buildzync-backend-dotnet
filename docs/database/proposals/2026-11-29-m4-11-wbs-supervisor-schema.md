# Schema Proposal — WBS Hierarchy Constraints & Supervisor Granularity (`M4-11` / `BZSTD-69`)

```metadata
request-id: PROP-M4-11-WBS-SUPERVISOR-20261129
status: PROPOSED
approval: NOT APPROVED
application: NOT APPLIED
proposer: Dev1 (in coordination with Dev2 ActiveProject)
reviewer: Dev1
module: PlanningQuality / Staffing
rationale: Enforce physical DB-level uniqueness and same-project / same-organisation tenant isolation on WBS ordering and supervisor assignments.
affected-tables: work_packages, milestones, project_tasks, task_dependencies, staff_assignments
field-mapping: Add UNIQUE(project_id, display_order) on work_packages; UNIQUE(work_package_id, sequence_order) and UNIQUE(project_id, work_package_id, id) on milestones; UNIQUE(project_id, task_code) + optional parent_task_id + supervisor_id FK on project_tasks; composite (project_id, id) FKs across task_dependencies -> project_tasks; UNIQUE(org_id, user_id, project_id, assigned_role) WHERE is_active = true on staff_assignments
api-impact: Aligns DB constraints with WbsHierarchyValidator and EfStaffingAndForecastWorkspaces
compatibility: Requires pre-migration data audit to deduplicate any legacy test rows violating unique sequence/order or dual active assignments
rollout: Dev2 + PO approve granularity & ID policy -> Dev1 generates single ordered EF migration after backfill verification
rollback: Drop newly added unique/composite indexes & FKs in Down(); non-destructive to table rows
tenant-impact: Composite FK (project_id, work_package_id) -> work_packages(project_id, id) eliminates cross-project WBS linking at PostgreSQL level
security-impact: Prevents cross-organisation supervisor assignment elevation (`staff_assignments.org_id` must match project awarded org)
tests: WbsHierarchyValidatorTests & M4SchemaGovernanceTests verify domain invariants offline; DB uniqueness/FK SQLSTATE tests remain NOT_RUN
migration-order: Ordered after 20261126164701_AddM3ActivationOutboxAndConfirmationState
```

## Open Policy Questions Blocking Migration
1. **Supervisor Assignment Granularity**: Can one `SiteSupervisor` hold multiple `work_package_id` scopes per project, or is assignment strictly `(org_id, user_id, project_id)` project-wide?
2. **Guid vs Canonical Prefixed String IDs**: Currently `DbIdCodec` bridges Domain `Guid` (`WorkPackage.Id`) to DB `varchar(64)` (`wp_...` / GUID). Confirm whether M4+ endpoints continue using `DbIdCodec` or standardize on `Guid` string formatting (`D`) for new rows.
3. **Subtask Depth (`parent_task_id`)**: Confirm whether `project_tasks` adds self-referential nullable `parent_task_id` (already checked absent in `M4SchemaGovernanceTests`) or restricts subtasks solely to `rectification_subtask_id`.
