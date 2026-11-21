using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddWorkforceAndDailyEvidence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "attendance_muster_verifications",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Day"),
                    supervisor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    muster_photo_url = table.Column<string>(type: "text", nullable: true),
                    worker_count_present = table.Column<int>(type: "integer", nullable: false),
                    geo_latitude = table.Column<decimal>(type: "numeric(10,7)", precision: 10, scale: 7, nullable: false),
                    geo_longitude = table.Column<decimal>(type: "numeric(10,7)", precision: 10, scale: 7, nullable: false),
                    verified_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    verification_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Pending"),
                    photo_purged_after_verification = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    storage_delete_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "NotRequested"),
                    storage_deleted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    muster_file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_muster_verifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_attendance_muster_verifications_file_assets_muster_file_ass~",
                        column: x => x.muster_file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_attendance_muster_verifications_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_attendance_muster_verifications_users_supervisor_user_id",
                        column: x => x.supervisor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_attendance_muster_verifications_users_verified_by_pm_user_id",
                        column: x => x.verified_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "daily_site_reports",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    report_date = table.Column<DateOnly>(type: "date", nullable: false),
                    weather_condition = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    temperature_c = table.Column<decimal>(type: "numeric(4,1)", precision: 4, scale: 1, nullable: true),
                    site_supervisor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    summary_of_work = table.Column<string>(type: "text", nullable: false),
                    labour_headcount = table.Column<int>(type: "integer", nullable: false),
                    machinery_on_site = table.Column<string>(type: "text", nullable: true),
                    deliveries_received = table.Column<string>(type: "text", nullable: true),
                    delays_or_stoppages = table.Column<string>(type: "text", nullable: true),
                    safety_incidents = table.Column<string>(type: "text", nullable: false, defaultValue: "None"),
                    photos = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Submitted"),
                    pm_approved_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    version_no = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    reviewed_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    published_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    return_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_daily_site_reports", x => x.id);
                    table.ForeignKey(
                        name: "FK_daily_site_reports_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_daily_site_reports_users_published_by_pm_user_id",
                        column: x => x.published_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_daily_site_reports_users_reviewed_by_pm_user_id",
                        column: x => x.reviewed_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_daily_site_reports_users_site_supervisor_user_id",
                        column: x => x.site_supervisor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "safety_incidents",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reported_by_supervisor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    severity = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    summary = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    reviewed_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_safety_incidents", x => x.id);
                    table.ForeignKey(
                        name: "FK_safety_incidents_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_safety_incidents_users_reported_by_supervisor_user_id",
                        column: x => x.reported_by_supervisor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_safety_incidents_users_reviewed_by_pm_user_id",
                        column: x => x.reviewed_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "workforce_members",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    full_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    trade_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    skill_level = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    daily_wage_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    nic_or_reg_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Active"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workforce_members", x => x.id);
                    table.ForeignKey(
                        name: "FK_workforce_members_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "daily_report_review_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    report_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    from_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    to_status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_daily_report_review_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_daily_report_review_events_daily_site_reports_report_id",
                        column: x => x.report_id,
                        principalTable: "daily_site_reports",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_daily_report_review_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "attendance_records",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    workforce_member_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Day"),
                    check_in_time = table.Column<TimeOnly>(type: "time", nullable: true),
                    check_out_time = table.Column<TimeOnly>(type: "time", nullable: true),
                    hours_worked = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: false, defaultValue: 8.00m),
                    is_present = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    supervisor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    verification_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "PendingPM"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    correction_reason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_attendance_records", x => x.id);
                    table.ForeignKey(
                        name: "FK_attendance_records_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_attendance_records_users_supervisor_user_id",
                        column: x => x.supervisor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_attendance_records_workforce_members_workforce_member_id",
                        column: x => x.workforce_member_id,
                        principalTable: "workforce_members",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "workforce_daily_allocations",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    workforce_member_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    duty_date = table.Column<DateOnly>(type: "date", nullable: false),
                    shift_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    allocated_by_supervisor_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workforce_daily_allocations", x => x.id);
                    table.ForeignKey(
                        name: "FK_workforce_daily_allocations_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_workforce_daily_allocations_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_workforce_daily_allocations_users_allocated_by_supervisor_id",
                        column: x => x.allocated_by_supervisor_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_workforce_daily_allocations_workforce_members_workforce_mem~",
                        column: x => x.workforce_member_id,
                        principalTable: "workforce_members",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_attendance_muster_verifications_muster_file_asset_id",
                table: "attendance_muster_verifications",
                column: "muster_file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_muster_verifications_project_id",
                table: "attendance_muster_verifications",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_muster_verifications_supervisor_user_id",
                table: "attendance_muster_verifications",
                column: "supervisor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_muster_verifications_verified_by_pm_user_id",
                table: "attendance_muster_verifications",
                column: "verified_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_records_project_id_workforce_member_id_date_shif~",
                table: "attendance_records",
                columns: new[] { "project_id", "workforce_member_id", "date", "shift_type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_attendance_records_supervisor_user_id",
                table: "attendance_records",
                column: "supervisor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_attendance_records_workforce_member_id",
                table: "attendance_records",
                column: "workforce_member_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_report_review_events_actor_user_id",
                table: "daily_report_review_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_report_review_events_report_id",
                table: "daily_report_review_events",
                column: "report_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_site_reports_project_id_report_date_site_supervisor_u~",
                table: "daily_site_reports",
                columns: new[] { "project_id", "report_date", "site_supervisor_user_id", "version_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_daily_site_reports_published_by_pm_user_id",
                table: "daily_site_reports",
                column: "published_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_site_reports_reviewed_by_pm_user_id",
                table: "daily_site_reports",
                column: "reviewed_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_daily_site_reports_site_supervisor_user_id",
                table: "daily_site_reports",
                column: "site_supervisor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_safety_incidents_project_id",
                table: "safety_incidents",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_safety_incidents_reported_by_supervisor_user_id",
                table: "safety_incidents",
                column: "reported_by_supervisor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_safety_incidents_reviewed_by_pm_user_id",
                table: "safety_incidents",
                column: "reviewed_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_workforce_daily_allocations_allocated_by_supervisor_id",
                table: "workforce_daily_allocations",
                column: "allocated_by_supervisor_id");

            migrationBuilder.CreateIndex(
                name: "IX_workforce_daily_allocations_project_id",
                table: "workforce_daily_allocations",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_workforce_daily_allocations_task_id",
                table: "workforce_daily_allocations",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_workforce_daily_allocations_workforce_member_id",
                table: "workforce_daily_allocations",
                column: "workforce_member_id");

            migrationBuilder.CreateIndex(
                name: "IX_workforce_members_org_id",
                table: "workforce_members",
                column: "org_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "attendance_muster_verifications");

            migrationBuilder.DropTable(
                name: "attendance_records");

            migrationBuilder.DropTable(
                name: "daily_report_review_events");

            migrationBuilder.DropTable(
                name: "safety_incidents");

            migrationBuilder.DropTable(
                name: "workforce_daily_allocations");

            migrationBuilder.DropTable(
                name: "daily_site_reports");

            migrationBuilder.DropTable(
                name: "workforce_members");
        }
    }
}
