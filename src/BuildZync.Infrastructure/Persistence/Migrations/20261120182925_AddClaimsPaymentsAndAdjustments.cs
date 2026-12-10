using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddClaimsPaymentsAndAdjustments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contract_adjustment_entries",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agreement_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    posted_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    approved_by_owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reverses_entry_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    posted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contract_adjustment_entries", x => x.id);
                    table.ForeignKey(
                        name: "FK_contract_adjustment_entries_agreements_agreement_id",
                        column: x => x.agreement_id,
                        principalTable: "agreements",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contract_adjustment_entries_contract_adjustment_entries_rev~",
                        column: x => x.reverses_entry_id,
                        principalTable: "contract_adjustment_entries",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contract_adjustment_entries_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contract_adjustment_entries_users_approved_by_owner_user_id",
                        column: x => x.approved_by_owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contract_adjustment_entries_users_posted_by_user_id",
                        column: x => x.posted_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "milestone_claims",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    milestone_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    claim_number = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    claim_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "MilestoneProgress"),
                    base_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    variation_amount_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    unforeseen_amount_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    total_claimed_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    rejection_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    source_reference_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    approved_by_owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_milestone_claims", x => x.id);
                    table.ForeignKey(
                        name: "FK_milestone_claims_milestones_milestone_id",
                        column: x => x.milestone_id,
                        principalTable: "milestones",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_milestone_claims_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_milestone_claims_users_approved_by_owner_user_id",
                        column: x => x.approved_by_owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "claim_line_items",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    claim_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    source_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_claim_line_items", x => x.id);
                    table.ForeignKey(
                        name: "FK_claim_line_items_milestone_claims_claim_id",
                        column: x => x.claim_id,
                        principalTable: "milestone_claims",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "external_payment_records",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    claim_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    payment_ref = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    payment_method = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    bank_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    amount_paid_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    payment_date = table.Column<DateOnly>(type: "date", nullable: false),
                    slip_image_url = table.Column<string>(type: "text", nullable: true),
                    pm_verification_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "PendingPM"),
                    verified_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    notes = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    received_amount_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    reconciled_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    slip_file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_payment_records", x => x.id);
                    table.ForeignKey(
                        name: "FK_external_payment_records_file_assets_slip_file_asset_id",
                        column: x => x.slip_file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_payment_records_milestone_claims_claim_id",
                        column: x => x.claim_id,
                        principalTable: "milestone_claims",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_payment_records_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_payment_records_users_verified_by_pm_user_id",
                        column: x => x.verified_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "external_payment_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    claim_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    payment_record_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    actor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_external_payment_events", x => x.id);
                    table.CheckConstraint("ck_external_payment_events_amount_minor_units", "amount_minor_units > 0");
                    table.ForeignKey(
                        name: "FK_external_payment_events_external_payment_records_payment_re~",
                        column: x => x.payment_record_id,
                        principalTable: "external_payment_records",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_payment_events_milestone_claims_claim_id",
                        column: x => x.claim_id,
                        principalTable: "milestone_claims",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_payment_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_external_payment_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "payment_allocations",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    payment_event_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    claim_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    allocated_amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    allocated_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_allocations", x => x.id);
                    table.CheckConstraint("ck_payment_allocations_allocated_amount_minor_units", "allocated_amount_minor_units > 0");
                    table.ForeignKey(
                        name: "FK_payment_allocations_external_payment_events_payment_event_id",
                        column: x => x.payment_event_id,
                        principalTable: "external_payment_events",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_payment_allocations_milestone_claims_claim_id",
                        column: x => x.claim_id,
                        principalTable: "milestone_claims",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_payment_allocations_users_allocated_by_user_id",
                        column: x => x.allocated_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_claim_line_items_claim_id",
                table: "claim_line_items",
                column: "claim_id");

            migrationBuilder.CreateIndex(
                name: "IX_contract_adjustment_entries_agreement_id",
                table: "contract_adjustment_entries",
                column: "agreement_id");

            migrationBuilder.CreateIndex(
                name: "IX_contract_adjustment_entries_approved_by_owner_user_id",
                table: "contract_adjustment_entries",
                column: "approved_by_owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_contract_adjustment_entries_posted_by_user_id",
                table: "contract_adjustment_entries",
                column: "posted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_contract_adjustment_entries_project_id_source_type_source_id",
                table: "contract_adjustment_entries",
                columns: new[] { "project_id", "source_type", "source_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_contract_adjustment_entries_reverses_entry_id",
                table: "contract_adjustment_entries",
                column: "reverses_entry_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_events_actor_user_id",
                table: "external_payment_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_events_claim_id",
                table: "external_payment_events",
                column: "claim_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_events_payment_record_id",
                table: "external_payment_events",
                column: "payment_record_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_events_project_id",
                table: "external_payment_events",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_records_claim_id",
                table: "external_payment_records",
                column: "claim_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_records_project_id",
                table: "external_payment_records",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_records_slip_file_asset_id",
                table: "external_payment_records",
                column: "slip_file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_external_payment_records_verified_by_pm_user_id",
                table: "external_payment_records",
                column: "verified_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_approved_by_owner_user_id",
                table: "milestone_claims",
                column: "approved_by_owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_claim_number",
                table: "milestone_claims",
                column: "claim_number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_milestone_id",
                table: "milestone_claims",
                column: "milestone_id");

            migrationBuilder.CreateIndex(
                name: "IX_milestone_claims_project_id",
                table: "milestone_claims",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_allocated_by_user_id",
                table: "payment_allocations",
                column: "allocated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_claim_id",
                table: "payment_allocations",
                column: "claim_id");

            migrationBuilder.CreateIndex(
                name: "IX_payment_allocations_payment_event_id",
                table: "payment_allocations",
                column: "payment_event_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "claim_line_items");

            migrationBuilder.DropTable(
                name: "contract_adjustment_entries");

            migrationBuilder.DropTable(
                name: "payment_allocations");

            migrationBuilder.DropTable(
                name: "external_payment_events");

            migrationBuilder.DropTable(
                name: "external_payment_records");

            migrationBuilder.DropTable(
                name: "milestone_claims");
        }
    }
}
