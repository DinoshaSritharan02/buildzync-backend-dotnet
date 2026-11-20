using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTenderQuotationsAndAgreements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "tender_rounds",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    kind = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    submission_deadline_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    target_budget_disclosed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    scope_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_rounds", x => x.id);
                    table.ForeignKey(
                        name: "FK_tender_rounds_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_rounds_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "agreement_signatures",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agreement_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    signer_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    signer_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    action = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    agreement_version = table.Column<int>(type: "integer", nullable: false),
                    document_sha256 = table.Column<string>(type: "char(64)", maxLength: 64, nullable: false),
                    signed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    ip_hash = table.Column<string>(type: "char(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agreement_signatures", x => x.id);
                    table.ForeignKey(
                        name: "FK_agreement_signatures_users_signer_user_id",
                        column: x => x.signer_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "agreements",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quotation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    contract_ref_no = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agreed_contract_sum_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    retention_pct = table.Column<decimal>(type: "numeric(4,2)", precision: 4, scale: 2, nullable: false, defaultValue: 5.00m),
                    defect_liability_months = table.Column<int>(type: "integer", nullable: false, defaultValue: 12),
                    owner_signed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    owner_signed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    contractor_signed = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    contractor_signed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    contract_document_url = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    activated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    agreement_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    document_sha256 = table.Column<string>(type: "char(64)", maxLength: 64, nullable: true),
                    agreed_start_date = table.Column<DateOnly>(type: "date", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_agreements", x => x.id);
                    table.ForeignKey(
                        name: "FK_agreements_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_agreements_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_agreements_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "quotation_clarifications",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quotation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sender_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    recipient_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    message_text = table.Column<string>(type: "text", nullable: false),
                    attachment_url = table.Column<string>(type: "text", nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quotation_clarifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_quotation_clarifications_users_recipient_user_id",
                        column: x => x.recipient_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quotation_clarifications_users_sender_user_id",
                        column: x => x.sender_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "quotation_line_items",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quotation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    item_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    rate_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    is_optional = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quotation_line_items", x => x.id);
                    table.CheckConstraint("ck_quotation_line_items_amount_minor_units", "amount_minor_units IS NULL OR amount_minor_units >= 0");
                });

            migrationBuilder.CreateTable(
                name: "quotations",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tender_invitation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    submitted_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quotation_ref_no = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    total_bid_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    proposed_duration_months = table.Column<int>(type: "integer", nullable: false),
                    payment_terms_text = table.Column<string>(type: "text", nullable: false),
                    validity_days = table.Column<int>(type: "integer", nullable: false, defaultValue: 30),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    boq_file_url = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    version_no = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    supersedes_quotation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    proposed_start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    estimated_completion_date = table.Column<DateOnly>(type: "date", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_quotations", x => x.id);
                    table.ForeignKey(
                        name: "FK_quotations_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quotations_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quotations_quotations_supersedes_quotation_id",
                        column: x => x.supersedes_quotation_id,
                        principalTable: "quotations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_quotations_users_submitted_by_user_id",
                        column: x => x.submitted_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "tender_invitations",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    invited_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tender_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    tender_ref_no = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    submission_deadline = table.Column<DateOnly>(type: "date", nullable: false),
                    submitted_quotation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    declined_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    tender_round_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    accepted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    response_due_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_invitations", x => x.id);
                    table.ForeignKey(
                        name: "FK_tender_invitations_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_invitations_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_invitations_quotations_submitted_quotation_id",
                        column: x => x.submitted_quotation_id,
                        principalTable: "quotations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_invitations_tender_rounds_tender_round_id",
                        column: x => x.tender_round_id,
                        principalTable: "tender_rounds",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_invitations_users_invited_by_user_id",
                        column: x => x.invited_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "tender_addendum_notes",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tender_invitation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    author_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    note_text = table.Column<string>(type: "text", nullable: false),
                    attachment_url = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    tender_round_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    version_no = table.Column<int>(type: "integer", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_addendum_notes", x => x.id);
                    table.ForeignKey(
                        name: "FK_tender_addendum_notes_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_addendum_notes_tender_invitations_tender_invitation_~",
                        column: x => x.tender_invitation_id,
                        principalTable: "tender_invitations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_addendum_notes_tender_rounds_tender_round_id",
                        column: x => x.tender_round_id,
                        principalTable: "tender_rounds",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_addendum_notes_users_author_user_id",
                        column: x => x.author_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "tender_invitation_documents",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    tender_invitation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_attachment_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    shared_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_tender_invitation_documents", x => x.id);
                    table.ForeignKey(
                        name: "FK_tender_invitation_documents_project_attachments_project_att~",
                        column: x => x.project_attachment_id,
                        principalTable: "project_attachments",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_invitation_documents_tender_invitations_tender_invit~",
                        column: x => x.tender_invitation_id,
                        principalTable: "tender_invitations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_tender_invitation_documents_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_agreement_signatures_agreement_id",
                table: "agreement_signatures",
                column: "agreement_id");

            migrationBuilder.CreateIndex(
                name: "IX_agreement_signatures_signer_user_id",
                table: "agreement_signatures",
                column: "signer_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_agreements_contract_ref_no",
                table: "agreements",
                column: "contract_ref_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_agreements_org_id",
                table: "agreements",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_agreements_owner_user_id",
                table: "agreements",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_agreements_project_id",
                table: "agreements",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_agreements_quotation_id",
                table: "agreements",
                column: "quotation_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotation_clarifications_quotation_id",
                table: "quotation_clarifications",
                column: "quotation_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotation_clarifications_recipient_user_id",
                table: "quotation_clarifications",
                column: "recipient_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotation_clarifications_sender_user_id",
                table: "quotation_clarifications",
                column: "sender_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotation_line_items_quotation_id",
                table: "quotation_line_items",
                column: "quotation_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotations_org_id",
                table: "quotations",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotations_project_id",
                table: "quotations",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotations_quotation_ref_no",
                table: "quotations",
                column: "quotation_ref_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_quotations_submitted_by_user_id",
                table: "quotations",
                column: "submitted_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotations_supersedes_quotation_id",
                table: "quotations",
                column: "supersedes_quotation_id");

            migrationBuilder.CreateIndex(
                name: "IX_quotations_tender_invitation_id_version_no",
                table: "quotations",
                columns: new[] { "tender_invitation_id", "version_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tender_addendum_notes_author_user_id",
                table: "tender_addendum_notes",
                column: "author_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_addendum_notes_project_id",
                table: "tender_addendum_notes",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_addendum_notes_tender_invitation_id",
                table: "tender_addendum_notes",
                column: "tender_invitation_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_addendum_notes_tender_round_id",
                table: "tender_addendum_notes",
                column: "tender_round_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitation_documents_created_by_user_id",
                table: "tender_invitation_documents",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitation_documents_project_attachment_id",
                table: "tender_invitation_documents",
                column: "project_attachment_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitation_documents_tender_invitation_id",
                table: "tender_invitation_documents",
                column: "tender_invitation_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitations_invited_by_user_id",
                table: "tender_invitations",
                column: "invited_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitations_org_id",
                table: "tender_invitations",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitations_project_id",
                table: "tender_invitations",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitations_submitted_quotation_id",
                table: "tender_invitations",
                column: "submitted_quotation_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitations_tender_ref_no",
                table: "tender_invitations",
                column: "tender_ref_no",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tender_invitations_tender_round_id_org_id",
                table: "tender_invitations",
                columns: new[] { "tender_round_id", "org_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_tender_rounds_owner_user_id",
                table: "tender_rounds",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_tender_rounds_project_id",
                table: "tender_rounds",
                column: "project_id");

            migrationBuilder.AddForeignKey(
                name: "FK_agreement_signatures_agreements_agreement_id",
                table: "agreement_signatures",
                column: "agreement_id",
                principalTable: "agreements",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "FK_agreements_quotations_quotation_id",
                table: "agreements",
                column: "quotation_id",
                principalTable: "quotations",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "FK_quotation_clarifications_quotations_quotation_id",
                table: "quotation_clarifications",
                column: "quotation_id",
                principalTable: "quotations",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "FK_quotation_line_items_quotations_quotation_id",
                table: "quotation_line_items",
                column: "quotation_id",
                principalTable: "quotations",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_quotations_tender_invitations_tender_invitation_id",
                table: "quotations",
                column: "tender_invitation_id",
                principalTable: "tender_invitations",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_tender_invitations_quotations_submitted_quotation_id",
                table: "tender_invitations");

            migrationBuilder.DropTable(
                name: "agreement_signatures");

            migrationBuilder.DropTable(
                name: "quotation_clarifications");

            migrationBuilder.DropTable(
                name: "quotation_line_items");

            migrationBuilder.DropTable(
                name: "tender_addendum_notes");

            migrationBuilder.DropTable(
                name: "tender_invitation_documents");

            migrationBuilder.DropTable(
                name: "agreements");

            migrationBuilder.DropTable(
                name: "quotations");

            migrationBuilder.DropTable(
                name: "tender_invitations");

            migrationBuilder.DropTable(
                name: "tender_rounds");
        }
    }
}
