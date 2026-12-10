using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCommercialDocumentsAndHandover : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "contractor_cost_plan_lines",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    subcategory = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    planned_cost_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    committed_cost_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    actual_cost_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    variance_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contractor_cost_plan_lines", x => x.id);
                    table.ForeignKey(
                        name: "FK_contractor_cost_plan_lines_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contractor_cost_plan_lines_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "contractor_expenses",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    expense_date = table.Column<DateOnly>(type: "date", nullable: false),
                    category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    description = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    payment_mode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    paid_to = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    receipt_url = table.Column<string>(type: "text", nullable: true),
                    logged_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contractor_expenses", x => x.id);
                    table.ForeignKey(
                        name: "FK_contractor_expenses_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contractor_expenses_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contractor_expenses_users_logged_by_user_id",
                        column: x => x.logged_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "contractor_reviews",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    rating_overall = table.Column<int>(type: "integer", nullable: true),
                    rating_punctuality = table.Column<int>(type: "integer", nullable: true),
                    rating_quality = table.Column<int>(type: "integer", nullable: true),
                    rating_budget = table.Column<int>(type: "integer", nullable: true),
                    review_title = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    review_text = table.Column<string>(type: "text", nullable: false),
                    is_public = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    verified_by_platform = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_contractor_reviews", x => x.id);
                    table.CheckConstraint("ck_contractor_reviews_rating_budget", "rating_budget IS NULL OR (rating_budget BETWEEN 1 AND 5)");
                    table.CheckConstraint("ck_contractor_reviews_rating_overall", "rating_overall IS NULL OR (rating_overall BETWEEN 1 AND 5)");
                    table.CheckConstraint("ck_contractor_reviews_rating_punctuality", "rating_punctuality IS NULL OR (rating_punctuality BETWEEN 1 AND 5)");
                    table.CheckConstraint("ck_contractor_reviews_rating_quality", "rating_quality IS NULL OR (rating_quality BETWEEN 1 AND 5)");
                    table.ForeignKey(
                        name: "FK_contractor_reviews_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contractor_reviews_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_contractor_reviews_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "digital_handovers",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    completion_certificate_url = table.Column<string>(type: "text", nullable: true),
                    keys_handed_over_date = table.Column<DateOnly>(type: "date", nullable: true),
                    warranty_docs_pack_url = table.Column<string>(type: "text", nullable: true),
                    final_payment_cleared = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    return_reason = table.Column<string>(type: "text", nullable: true),
                    handed_over_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    accepted_by_owner_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    acknowledged_by_owner_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    completion_file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    warranty_file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_digital_handovers", x => x.id);
                    table.ForeignKey(
                        name: "FK_digital_handovers_file_assets_completion_file_asset_id",
                        column: x => x.completion_file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_digital_handovers_file_assets_warranty_file_asset_id",
                        column: x => x.warranty_file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_digital_handovers_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_digital_handovers_users_acknowledged_by_owner_user_id",
                        column: x => x.acknowledged_by_owner_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_digital_handovers_users_handed_over_by_pm_user_id",
                        column: x => x.handed_over_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "machinery_rentals",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    equipment_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    supplier_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    start_date = table.Column<DateOnly>(type: "date", nullable: false),
                    end_date = table.Column<DateOnly>(type: "date", nullable: true),
                    daily_rate_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    total_cost_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    operator_included = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Active"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_machinery_rentals", x => x.id);
                    table.ForeignKey(
                        name: "FK_machinery_rentals_external_vendors_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "external_vendors",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_machinery_rentals_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_machinery_rentals_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "project_chat_threads",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    thread_kind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    visibility = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    created_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_chat_threads", x => x.id);
                    table.ForeignKey(
                        name: "FK_project_chat_threads_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_chat_threads_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "project_documents",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    doc_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    current_revision = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Rev-01"),
                    file_url = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Current"),
                    uploaded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    requires_owner_acknowledgement = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    acknowledged_by_owner_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    owner_publication_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Internal")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_documents", x => x.id);
                    table.ForeignKey(
                        name: "FK_project_documents_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_documents_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "variation_requests",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    request_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    cost_impact_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    time_impact_days = table.Column<int>(type: "integer", nullable: false),
                    initiator_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    initiator_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    owner_approval_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Pending"),
                    contractor_approval_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Pending"),
                    applied_to_contract = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    rejection_reason = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variation_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_variation_requests_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_variation_requests_users_initiator_user_id",
                        column: x => x.initiator_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "handover_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    handover_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    event_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    actor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    evidence_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_handover_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_handover_events_digital_handovers_handover_id",
                        column: x => x.handover_id,
                        principalTable: "digital_handovers",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_handover_events_file_assets_evidence_file_id",
                        column: x => x.evidence_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_handover_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_handover_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "project_chat_messages",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    thread_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sender_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    body_text = table.Column<string>(type: "text", nullable: false),
                    source_locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    ai_translation_json = table.Column<string>(type: "jsonb", nullable: true),
                    attachment_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    sent_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_chat_messages", x => x.id);
                    table.ForeignKey(
                        name: "FK_project_chat_messages_file_assets_attachment_file_id",
                        column: x => x.attachment_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_chat_messages_project_chat_threads_thread_id",
                        column: x => x.thread_id,
                        principalTable: "project_chat_threads",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_chat_messages_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_chat_messages_users_sender_user_id",
                        column: x => x.sender_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "document_revisions",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    document_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    revision_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    uploaded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    review_state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    publication_state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Internal"),
                    published_by_pm_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    published_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    acknowledged_by_owner_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_revisions", x => x.id);
                    table.ForeignKey(
                        name: "FK_document_revisions_file_assets_file_asset_id",
                        column: x => x.file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_document_revisions_project_documents_document_id",
                        column: x => x.document_id,
                        principalTable: "project_documents",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_document_revisions_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_document_revisions_users_published_by_pm_user_id",
                        column: x => x.published_by_pm_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_document_revisions_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "unforeseen_work_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reported_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    impact_estimate_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    owner_ack_status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Pending"),
                    linked_variation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_unforeseen_work_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_unforeseen_work_events_project_tasks_task_id",
                        column: x => x.task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_unforeseen_work_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_unforeseen_work_events_users_reported_by_user_id",
                        column: x => x.reported_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_unforeseen_work_events_variation_requests_linked_variation_~",
                        column: x => x.linked_variation_id,
                        principalTable: "variation_requests",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "variation_line_items",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    variation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    line_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    item_description = table.Column<string>(type: "text", nullable: false),
                    qty = table.Column<decimal>(type: "numeric(14,3)", precision: 14, scale: 3, nullable: false),
                    unit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    unit_rate_minor_units = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    amount_minor_units = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_variation_line_items", x => x.id);
                    table.ForeignKey(
                        name: "FK_variation_line_items_variation_requests_variation_id",
                        column: x => x.variation_id,
                        principalTable: "variation_requests",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "document_comments",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    document_revision_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    sender_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    page_number = table.Column<int>(type: "integer", nullable: true),
                    comment_text = table.Column<string>(type: "text", nullable: false),
                    visibility = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_comments", x => x.id);
                    table.ForeignKey(
                        name: "FK_document_comments_document_revisions_document_revision_id",
                        column: x => x.document_revision_id,
                        principalTable: "document_revisions",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_document_comments_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_document_comments_users_sender_user_id",
                        column: x => x.sender_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_contractor_cost_plan_lines_org_id",
                table: "contractor_cost_plan_lines",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_cost_plan_lines_project_id",
                table: "contractor_cost_plan_lines",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_expenses_logged_by_user_id",
                table: "contractor_expenses",
                column: "logged_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_expenses_org_id",
                table: "contractor_expenses",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_expenses_project_id",
                table: "contractor_expenses",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_reviews_org_id",
                table: "contractor_reviews",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_reviews_owner_user_id",
                table: "contractor_reviews",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_contractor_reviews_project_id_owner_user_id",
                table: "contractor_reviews",
                columns: new[] { "project_id", "owner_user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_acknowledged_by_owner_user_id",
                table: "digital_handovers",
                column: "acknowledged_by_owner_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_completion_file_asset_id",
                table: "digital_handovers",
                column: "completion_file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_handed_over_by_pm_user_id",
                table: "digital_handovers",
                column: "handed_over_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_project_id",
                table: "digital_handovers",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_digital_handovers_warranty_file_asset_id",
                table: "digital_handovers",
                column: "warranty_file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_comments_document_revision_id",
                table: "document_comments",
                column: "document_revision_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_comments_project_id",
                table: "document_comments",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_comments_sender_user_id",
                table: "document_comments",
                column: "sender_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_revisions_document_id_revision_code",
                table: "document_revisions",
                columns: new[] { "document_id", "revision_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_document_revisions_file_asset_id",
                table: "document_revisions",
                column: "file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_revisions_project_id",
                table: "document_revisions",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_revisions_published_by_pm_user_id",
                table: "document_revisions",
                column: "published_by_pm_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_document_revisions_uploaded_by_user_id",
                table: "document_revisions",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_handover_events_actor_user_id",
                table: "handover_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_handover_events_evidence_file_id",
                table: "handover_events",
                column: "evidence_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_handover_events_handover_id",
                table: "handover_events",
                column: "handover_id");

            migrationBuilder.CreateIndex(
                name: "IX_handover_events_project_id",
                table: "handover_events",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_machinery_rentals_org_id",
                table: "machinery_rentals",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_machinery_rentals_project_id",
                table: "machinery_rentals",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_machinery_rentals_supplier_id",
                table: "machinery_rentals",
                column: "supplier_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_chat_messages_attachment_file_id",
                table: "project_chat_messages",
                column: "attachment_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_chat_messages_project_id",
                table: "project_chat_messages",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_chat_messages_sender_user_id",
                table: "project_chat_messages",
                column: "sender_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_chat_messages_thread_id",
                table: "project_chat_messages",
                column: "thread_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_chat_threads_created_by_user_id",
                table: "project_chat_threads",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_chat_threads_project_id",
                table: "project_chat_threads",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_documents_project_id_doc_code",
                table: "project_documents",
                columns: new[] { "project_id", "doc_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_project_documents_uploaded_by_user_id",
                table: "project_documents",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_unforeseen_work_events_linked_variation_id",
                table: "unforeseen_work_events",
                column: "linked_variation_id");

            migrationBuilder.CreateIndex(
                name: "IX_unforeseen_work_events_project_id",
                table: "unforeseen_work_events",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_unforeseen_work_events_reported_by_user_id",
                table: "unforeseen_work_events",
                column: "reported_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_unforeseen_work_events_task_id",
                table: "unforeseen_work_events",
                column: "task_id");

            migrationBuilder.CreateIndex(
                name: "IX_variation_line_items_variation_id_line_code",
                table: "variation_line_items",
                columns: new[] { "variation_id", "line_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_initiator_user_id",
                table: "variation_requests",
                column: "initiator_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_project_id",
                table: "variation_requests",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_variation_requests_request_code",
                table: "variation_requests",
                column: "request_code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "contractor_cost_plan_lines");

            migrationBuilder.DropTable(
                name: "contractor_expenses");

            migrationBuilder.DropTable(
                name: "contractor_reviews");

            migrationBuilder.DropTable(
                name: "document_comments");

            migrationBuilder.DropTable(
                name: "handover_events");

            migrationBuilder.DropTable(
                name: "machinery_rentals");

            migrationBuilder.DropTable(
                name: "project_chat_messages");

            migrationBuilder.DropTable(
                name: "unforeseen_work_events");

            migrationBuilder.DropTable(
                name: "variation_line_items");

            migrationBuilder.DropTable(
                name: "document_revisions");

            migrationBuilder.DropTable(
                name: "digital_handovers");

            migrationBuilder.DropTable(
                name: "project_chat_threads");

            migrationBuilder.DropTable(
                name: "variation_requests");

            migrationBuilder.DropTable(
                name: "project_documents");
        }
    }
}
