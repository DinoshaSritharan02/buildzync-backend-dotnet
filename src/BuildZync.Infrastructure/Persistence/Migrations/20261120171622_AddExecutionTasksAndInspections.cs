using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddExecutionTasksAndInspections : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "work_packages",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    display_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_work_packages", x => x.id);
                    table.ForeignKey(
                        name: "FK_work_packages_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "milestones",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    work_package_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    sequence_order = table.Column<int>(type: "integer", nullable: false),
                    weight_percentage = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    target_date = table.Column<DateOnly>(type: "date", nullable: false),
                    revised_target_date = table.Column<DateOnly>(type: "date", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    planned_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    total_claimable_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    is_locked = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    approved_by_owner_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    baseline_locked_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_milestones", x => x.id);
                    table.ForeignKey(
                        name: "FK_milestones_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_milestones_work_packages_work_package_id",
                        column: x => x.work_package_id,
                        principalTable: "work_packages",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "milestone_snapshots",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    milestone_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    recorded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    snapshot_data = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_milestone_snapshots", x => x.id);
                    table.ForeignKey(
                        name: "FK_milestone_snapshots_milestones_milestone_id",
                        column: x => x.milestone_id,
                        principalTable: "milestones",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_milestone_snapshots_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "project_tasks",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    milestone_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    work_package_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    assigned_to_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Medium"),
                    planned_start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    planned_end_date = table.Column<DateOnly>(type: "date", nullable: false),
                    actual_start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    actual_end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    completion_pct = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    supervisor_signed_off = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    supervisor_signed_off_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    evidence_photos = table.Column<string>(type: "jsonb", nullable: false),
                    owner_issue_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "None"),
                    owner_issue_note = table.Column<string>(type: "text", nullable: true),
                    owner_issue_flagged_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    rectification_subtask_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    owner_accepted = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    owner_accepted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    published_to_owner = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    published_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    owner_viewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_tasks", x => x.id);
                    table.ForeignKey(
                        name: "FK_project_tasks_milestones_milestone_id",
                        column: x => x.milestone_id,
                        principalTable: "milestones",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_tasks_project_tasks_rectification_subtask_id",
                        column: x => x.rectification_subtask_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_tasks_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_tasks_users_assigned_to_user_id",
                        column: x => x.assigned_to_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_tasks_users_published_by_pm_user_id",
                        column: x => x.published_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_tasks_work_packages_work_package_id",
                        column: x => x.work_package_id,
                        principalTable: "work_packages",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "quality_inspections",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    milestone_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    inspector_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    inspection_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    inspection_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    checklist_results = table.Column<string>(type: "jsonb", nullable: false),
                    remarks = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quality_inspections", x => x.id);
                    table.ForeignKey(
                        name: "FK_quality_inspections_milestones_milestone_id",
                        column: x => x.milestone_id,
                        principalTable: "milestones",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quality_inspections_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quality_inspections_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quality_inspections_users_inspector_user_id",
                        column: x => x.inspector_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "task_chat_messages",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sender_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sender_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    message_text = table.Column<string>(type: "text", nullable: false),
                    photo_url = table.Column<string>(type: "text", nullable: true),
                    is_defect_clarification = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_chat_messages", x => x.id);
                    table.ForeignKey(
                        name: "FK_task_chat_messages_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_chat_messages_users_sender_user_id",
                        column: x => x.sender_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "task_defect_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    round_no = table.Column<int>(type: "integer", nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    issue_note = table.Column<string>(type: "text", nullable: true),
                    rectification_task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    evidence_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_defect_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_task_defect_events_file_assets_evidence_file_id",
                        column: x => x.evidence_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_defect_events_project_tasks_rectification_task_id",
                        column: x => x.rectification_task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_defect_events_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_defect_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_defect_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "task_dependencies",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    depends_on_task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    dependency_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "FinishStart"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_dependencies", x => x.id);
                    table.CheckConstraint("ck_task_dependency_not_self", "task_id <> depends_on_task_id");
                    table.ForeignKey(
                        name: "FK_task_dependencies_project_tasks_depends_on_task_id",
                        column: x => x.depends_on_task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_dependencies_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_dependencies_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "task_evidence",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    submitted_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    evidence_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    review_state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    published_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_evidence", x => x.id);
                    table.ForeignKey(
                        name: "FK_task_evidence_file_assets_file_asset_id",
                        column: x => x.file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_evidence_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_evidence_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_evidence_users_published_by_pm_user_id",
                        column: x => x.published_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_evidence_users_submitted_by_user_id",
                        column: x => x.submitted_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "task_state_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    event_type = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    from_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    to_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_task_state_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_task_state_events_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_state_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_task_state_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "technical_rfis",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    raised_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    assigned_to_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    rfi_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    question_text = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    urgency = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Medium"),
                    response_text = table.Column<string>(type: "text", nullable: true),
                    responded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    responded_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_technical_rfis", x => x.id);
                    table.ForeignKey(
                        name: "FK_technical_rfis_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_technical_rfis_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_technical_rfis_users_assigned_to_user_id",
                        column: x => x.assigned_to_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_technical_rfis_users_raised_by_user_id",
                        column: x => x.raised_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_technical_rfis_users_responded_by_user_id",
                        column: x => x.responded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_project_instructions_task_id",
                table: "project_instructions",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestone_snapshots_milestone_id",
                table: "milestone_snapshots",
                column: "milestone_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestone_snapshots_recorded_by_user_id",
                table: "milestone_snapshots",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestones_project_id",
                table: "milestones",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestones_work_package_id",
                table: "milestones",
                column: "work_package_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_assigned_to_user_id",
                table: "project_tasks",
                column: "assigned_to_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_milestone_id",
                table: "project_tasks",
                column: "milestone_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_project_id",
                table: "project_tasks",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_published_by_pm_user_id",
                table: "project_tasks",
                column: "published_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_rectification_subtask_id",
                table: "project_tasks",
                column: "rectification_subtask_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_work_package_id",
                table: "project_tasks",
                column: "work_package_id");

            migrationBuilder.CreateIndex(
                name: "IX_quality_inspections_inspector_user_id",
                table: "quality_inspections",
                column: "inspector_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_quality_inspections_milestone_id",
                table: "quality_inspections",
                column: "milestone_id");

            migrationBuilder.CreateIndex(
                name: "IX_quality_inspections_project_id",
                table: "quality_inspections",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_quality_inspections_task_id",
                table: "quality_inspections",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_chat_messages_sender_user_id",
                table: "task_chat_messages",
                column: "sender_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_chat_messages_task_id",
                table: "task_chat_messages",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_defect_events_actor_user_id",
                table: "task_defect_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_defect_events_evidence_file_id",
                table: "task_defect_events",
                column: "evidence_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_defect_events_project_id",
                table: "task_defect_events",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_defect_events_rectification_task_id",
                table: "task_defect_events",
                column: "rectification_task_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_defect_events_task_id",
                table: "task_defect_events",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_dependencies_depends_on_task_id",
                table: "task_dependencies",
                column: "depends_on_task_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_dependencies_project_id",
                table: "task_dependencies",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_dependencies_task_id_depends_on_task_id",
                table: "task_dependencies",
                columns: new[] { "task_id", "depends_on_task_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_file_asset_id",
                table: "task_evidence",
                column: "file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_project_id",
                table: "task_evidence",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_published_by_pm_user_id",
                table: "task_evidence",
                column: "published_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_submitted_by_user_id",
                table: "task_evidence",
                column: "submitted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_task_id",
                table: "task_evidence",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_state_events_actor_user_id",
                table: "task_state_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_state_events_project_id",
                table: "task_state_events",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_state_events_task_id",
                table: "task_state_events",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_technical_rfis_assigned_to_user_id",
                table: "technical_rfis",
                column: "assigned_to_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_technical_rfis_project_id",
                table: "technical_rfis",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_technical_rfis_raised_by_user_id",
                table: "technical_rfis",
                column: "raised_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_technical_rfis_responded_by_user_id",
                table: "technical_rfis",
                column: "responded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_technical_rfis_rfi_number",
                table: "technical_rfis",
                column: "rfi_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_technical_rfis_task_id",
                table: "technical_rfis",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_work_packages_project_id",
                table: "work_packages",
                column: "project_id");

            migrationBuilder.AddForeignKey(
                name: "FK_project_instructions_project_tasks_task_id",
                table: "project_instructions",
                column: "task_id",
                principalTable: "project_tasks",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_project_instructions_project_tasks_task_id",
                table: "project_instructions");

            migrationBuilder.DropTable(
                name: "milestone_snapshots");

            migrationBuilder.DropTable(
                name: "quality_inspections");

            migrationBuilder.DropTable(
                name: "task_chat_messages");

            migrationBuilder.DropTable(
                name: "task_defect_events");

            migrationBuilder.DropTable(
                name: "task_dependencies");

            migrationBuilder.DropTable(
                name: "task_evidence");

            migrationBuilder.DropTable(
                name: "task_state_events");

            migrationBuilder.DropTable(
                name: "technical_rfis");

            migrationBuilder.DropTable(
                name: "project_tasks");

            migrationBuilder.DropTable(
                name: "milestones");

            migrationBuilder.DropTable(
                name: "work_packages");

            migrationBuilder.DropIndex(
                name: "IX_project_instructions_task_id",
                table: "project_instructions");
        }
    }
}
