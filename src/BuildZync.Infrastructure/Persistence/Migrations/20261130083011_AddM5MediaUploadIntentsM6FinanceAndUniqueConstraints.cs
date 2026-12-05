using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddM5MediaUploadIntentsM6FinanceAndUniqueConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_tender_invitation_documents_tender_invitation_id",
                table: "tender_invitation_documents");

            migrationBuilder.DropIndex(
                name: "IX_task_evidence_project_id",
                table: "task_evidence");

            migrationBuilder.DropIndex(
                name: "IX_purchase_order_lines_purchase_order_id",
                table: "purchase_order_lines");

            migrationBuilder.DropIndex(
                name: "IX_project_tasks_project_id",
                table: "project_tasks");

            migrationBuilder.DropIndex(
                name: "IX_file_assets_project_id",
                table: "file_assets");

            migrationBuilder.DropIndex(
                name: "IX_external_payment_records_claim_id",
                table: "external_payment_records");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_project_tasks_project_id_id",
                table: "project_tasks",
                columns: new[] { "project_id", "id" });

            migrationBuilder.CreateTable(
                name: "media_upload_intents",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    uploaded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    intended_mime_type = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    intended_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    completed_file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_media_upload_intents", x => x.id);
                    table.CheckConstraint("ck_media_upload_intents_attempt_count", "attempt_count >= 1");
                    table.CheckConstraint("ck_media_upload_intents_intended_size_bytes", "intended_size_bytes > 0 AND intended_size_bytes <= 15728640");
                    table.ForeignKey(
                        name: "FK_media_upload_intents_file_assets_completed_file_asset_id",
                        column: x => x.completed_file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_media_upload_intents_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_media_upload_intents_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_media_upload_intents_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_media_upload_intents_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitation_documents_tender_invitation_id_project_at~",
                table: "tender_invitation_documents",
                columns: new[] { "tender_invitation_id", "project_attachment_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_project_id_task_id",
                table: "task_evidence",
                columns: new[] { "project_id", "task_id" });

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_lines_purchase_order_id_item_code",
                table: "purchase_order_lines",
                columns: new[] { "purchase_order_id", "item_code" },
                unique: true,
                filter: "item_code IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_payment_event_id_claim_id",
                table: "payment_allocations",
                columns: new[] { "payment_event_id", "claim_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_milestone_claims_total_claimed_minor_units",
                table: "milestone_claims",
                sql: "total_claimed_minor_units >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_file_assets_project_id_id",
                table: "file_assets",
                columns: new[] { "project_id", "id" },
                unique: true);

            migrationBuilder.Sql("""
                DELETE FROM file_assets
                WHERE object_key LIKE 'intent://%' OR storage_state LIKE 'Intent:%';
                """);

            migrationBuilder.AddCheckConstraint(
                name: "ck_file_assets_object_key_safe",
                table: "file_assets",
                sql: "object_key NOT LIKE 'http%' AND object_key NOT LIKE 'intent://%'");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_records_claim_id_payment_ref",
                table: "external_payment_records",
                columns: new[] { "claim_id", "payment_ref" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_external_payment_records_amount_paid_minor_units",
                table: "external_payment_records",
                sql: "amount_paid_minor_units > 0");

            migrationBuilder.CreateIndex(
                name: "IX_media_upload_intents_completed_file_asset_id",
                table: "media_upload_intents",
                column: "completed_file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_media_upload_intents_org_id",
                table: "media_upload_intents",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_media_upload_intents_project_id",
                table: "media_upload_intents",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_media_upload_intents_task_id",
                table: "media_upload_intents",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_media_upload_intents_uploaded_by_user_id",
                table: "media_upload_intents",
                column: "uploaded_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_task_evidence_project_tasks_project_id_task_id",
                table: "task_evidence",
                columns: new[] { "project_id", "task_id" },
                principalTable: "project_tasks",
                principalColumns: new[] { "project_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_task_evidence_project_tasks_project_id_task_id",
                table: "task_evidence");

            migrationBuilder.DropTable(
                name: "media_upload_intents");

            migrationBuilder.DropIndex(
                name: "IX_tender_invitation_documents_tender_invitation_id_project_at~",
                table: "tender_invitation_documents");

            migrationBuilder.DropIndex(
                name: "IX_task_evidence_project_id_task_id",
                table: "task_evidence");

            migrationBuilder.DropIndex(
                name: "IX_purchase_order_lines_purchase_order_id_item_code",
                table: "purchase_order_lines");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_project_tasks_project_id_id",
                table: "project_tasks");

            migrationBuilder.DropIndex(
                name: "IX_payment_allocations_payment_event_id_claim_id",
                table: "payment_allocations");

            migrationBuilder.DropCheckConstraint(
                name: "ck_milestone_claims_total_claimed_minor_units",
                table: "milestone_claims");

            migrationBuilder.DropIndex(
                name: "IX_file_assets_project_id_id",
                table: "file_assets");

            migrationBuilder.DropCheckConstraint(
                name: "ck_file_assets_object_key_safe",
                table: "file_assets");

            migrationBuilder.DropIndex(
                name: "IX_external_payment_records_claim_id_payment_ref",
                table: "external_payment_records");

            migrationBuilder.DropCheckConstraint(
                name: "ck_external_payment_records_amount_paid_minor_units",
                table: "external_payment_records");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitation_documents_tender_invitation_id",
                table: "tender_invitation_documents",
                column: "tender_invitation_id");

            migrationBuilder.CreateIndex(
                name: "IX_task_evidence_project_id",
                table: "task_evidence",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_lines_purchase_order_id",
                table: "purchase_order_lines",
                column: "purchase_order_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_tasks_project_id",
                table: "project_tasks",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_file_assets_project_id",
                table: "file_assets",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_records_claim_id",
                table: "external_payment_records",
                column: "claim_id");
        }
    }
}
