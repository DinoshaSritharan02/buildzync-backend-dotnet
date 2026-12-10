using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialIdentityOrganisationProject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "organisations",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    owner_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    legal_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    trading_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    business_reg_no = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    cida_grade = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    location_summary = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    head_office_address = table.Column<string>(type: "text", nullable: false),
                    service_categories = table.Column<string>(type: "jsonb", nullable: false),
                    service_districts = table.Column<string>(type: "jsonb", nullable: false),
                    experience_years = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    on_time_rate_pct = table.Column<int>(type: "integer", nullable: true),
                    rating_avg = table.Column<decimal>(type: "numeric(3,2)", precision: 3, scale: 2, nullable: true),
                    review_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    completed_builds_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    bio = table.Column<string>(type: "text", nullable: true),
                    thumbnail_url = table.Column<string>(type: "text", nullable: true),
                    cover_image_url = table.Column<string>(type: "text", nullable: true),
                    verification_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    verified_scope_label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    verification_expires_at = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_organisations", x => x.id);
                    table.CheckConstraint("ck_organisations_on_time_rate_pct", "on_time_rate_pct IS NULL OR (on_time_rate_pct >= 0 AND on_time_rate_pct <= 100)");
                    table.CheckConstraint("ck_organisations_rating_avg", "rating_avg IS NULL OR (rating_avg >= 1.00 AND rating_avg <= 5.00)");
                });

            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    full_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    email = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    phone = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    password_hash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    must_change_password = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    account_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    account_state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    organisation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    address = table.Column<string>(type: "text", nullable: true),
                    nic_number = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    cida_owner_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    avatar_url = table.Column<string>(type: "text", nullable: true),
                    preferred_locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "en"),
                    title_label = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    mfa_enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    token_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    failed_login_attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    registered_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    last_login_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                    table.ForeignKey(
                        name: "FK_users_organisations_organisation_id",
                        column: x => x.organisation_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "projects",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    awarded_contractor_org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    project_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    project_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    location = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    district = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    expected_completion_date = table.Column<DateOnly>(type: "date", nullable: true),
                    requested_handover_months = table.Column<int>(type: "integer", nullable: false, defaultValue: 12),
                    current_phase = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "Draft"),
                    baseline_budget_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    approved_contract_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    total_paid_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    draft_readiness_pct = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    is_private_tender = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    origin_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "OwnerCreated"),
                    private_owner_link_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    owner_required_start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_projects", x => x.id);
                    table.CheckConstraint("ck_projects_baseline_budget_minor_units", "baseline_budget_minor_units IS NULL OR baseline_budget_minor_units >= 0");
                    table.ForeignKey(
                        name: "FK_projects_organisations_awarded_contractor_org_id",
                        column: x => x.awarded_contractor_org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_projects_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_organisations_business_reg_no",
                table: "organisations",
                column: "business_reg_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_organisations_owner_pm_user_id",
                table: "organisations",
                column: "owner_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_projects_awarded_contractor_org_id",
                table: "projects",
                column: "awarded_contractor_org_id");

            migrationBuilder.CreateIndex(
                name: "IX_projects_owner_user_id",
                table: "projects",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_projects_project_code",
                table: "projects",
                column: "project_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_email",
                table: "users",
                column: "email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_users_organisation_id",
                table: "users",
                column: "organisation_id");

            migrationBuilder.AddForeignKey(
                name: "FK_organisations_users_owner_pm_user_id",
                table: "organisations",
                column: "owner_pm_user_id",
                principalTable: "users",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_organisations_users_owner_pm_user_id",
                table: "organisations");

            migrationBuilder.DropTable(
                name: "projects");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "organisations");
        }
    }
}
