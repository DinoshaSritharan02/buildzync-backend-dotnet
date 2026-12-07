using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddStep1SchemaHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_variation_requests_project_id",
                table: "variation_requests");

            migrationBuilder.DropIndex(
                name: "IX_variation_requests_request_code",
                table: "variation_requests");

            migrationBuilder.DropIndex(
                name: "IX_milestone_claims_claim_number",
                table: "milestone_claims");

            migrationBuilder.DropIndex(
                name: "IX_milestone_claims_project_id",
                table: "milestone_claims");

            migrationBuilder.DropIndex(
                name: "IX_digital_handovers_project_id",
                table: "digital_handovers");

            migrationBuilder.AddColumn<string>(
                name: "decided_by_owner_user_id",
                table: "variation_requests",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "proposal_version",
                table: "variation_requests",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "client_meta_json",
                table: "project_chat_messages",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "account_status",
                table: "organisations",
                type: "character varying(24)",
                maxLength: 24,
                nullable: false,
                defaultValue: "Active");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "submitted_at",
                table: "milestone_claims",
                type: "timestamptz",
                nullable: true,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamptz");

            migrationBuilder.AddColumn<long>(
                name: "row_version",
                table: "external_payment_records",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.AddColumn<string>(
                name: "checklist_json",
                table: "digital_handovers",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<bool>(
                name: "is_final_locked",
                table: "digital_handovers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "package_version",
                table: "digital_handovers",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "private_documents_json",
                table: "digital_handovers",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<long>(
                name: "row_version",
                table: "digital_handovers",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.AddColumn<long>(
                name: "row_version",
                table: "daily_site_reports",
                type: "bigint",
                nullable: false,
                defaultValue: 1L);

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_decided_by_owner_user_id",
                table: "variation_requests",
                column: "decided_by_owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_project_id_request_code",
                table: "variation_requests",
                columns: new[] { "project_id", "request_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_project_id_claim_number",
                table: "milestone_claims",
                columns: new[] { "project_id", "claim_number" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_milestone_claims_component_amounts",
                table: "milestone_claims",
                sql: "base_amount_minor_units >= 0 AND variation_amount_minor_units >= 0 AND unforeseen_amount_minor_units >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "ck_external_payment_records_received_amount_minor_units",
                table: "external_payment_records",
                sql: "received_amount_minor_units IS NULL OR received_amount_minor_units >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_project_id",
                table: "digital_handovers",
                column: "project_id",
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_daily_site_reports_labour_headcount",
                table: "daily_site_reports",
                sql: "labour_headcount >= 0");

            migrationBuilder.AddForeignKey(
                name: "FK_variation_requests_users_decided_by_owner_user_id",
                table: "variation_requests",
                column: "decided_by_owner_user_id",
                principalTable: "users",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_variation_requests_users_decided_by_owner_user_id",
                table: "variation_requests");

            migrationBuilder.DropIndex(
                name: "IX_variation_requests_decided_by_owner_user_id",
                table: "variation_requests");

            migrationBuilder.DropIndex(
                name: "IX_variation_requests_project_id_request_code",
                table: "variation_requests");

            migrationBuilder.DropIndex(
                name: "IX_milestone_claims_project_id_claim_number",
                table: "milestone_claims");

            migrationBuilder.DropCheckConstraint(
                name: "ck_milestone_claims_component_amounts",
                table: "milestone_claims");

            migrationBuilder.DropCheckConstraint(
                name: "ck_external_payment_records_received_amount_minor_units",
                table: "external_payment_records");

            migrationBuilder.DropIndex(
                name: "IX_digital_handovers_project_id",
                table: "digital_handovers");

            migrationBuilder.DropCheckConstraint(
                name: "ck_daily_site_reports_labour_headcount",
                table: "daily_site_reports");

            migrationBuilder.DropColumn(
                name: "decided_by_owner_user_id",
                table: "variation_requests");

            migrationBuilder.DropColumn(
                name: "proposal_version",
                table: "variation_requests");

            migrationBuilder.DropColumn(
                name: "client_meta_json",
                table: "project_chat_messages");

            migrationBuilder.DropColumn(
                name: "account_status",
                table: "organisations");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "external_payment_records");

            migrationBuilder.DropColumn(
                name: "checklist_json",
                table: "digital_handovers");

            migrationBuilder.DropColumn(
                name: "is_final_locked",
                table: "digital_handovers");

            migrationBuilder.DropColumn(
                name: "package_version",
                table: "digital_handovers");

            migrationBuilder.DropColumn(
                name: "private_documents_json",
                table: "digital_handovers");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "digital_handovers");

            migrationBuilder.DropColumn(
                name: "row_version",
                table: "daily_site_reports");

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "submitted_at",
                table: "milestone_claims",
                type: "timestamptz",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamptz",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_project_id",
                table: "variation_requests",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_request_code",
                table: "variation_requests",
                column: "request_code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_claim_number",
                table: "milestone_claims",
                column: "claim_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_project_id",
                table: "milestone_claims",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_project_id",
                table: "digital_handovers",
                column: "project_id");
        }
    }
}
