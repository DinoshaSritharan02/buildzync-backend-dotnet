using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdministrationNotificationsAndAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "audit_log_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    entity_type = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    entity_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    action_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    actor_role = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ip_address = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    user_agent = table.Column<string>(type: "text", nullable: true),
                    summary = table.Column<string>(type: "text", nullable: false),
                    rationale = table.Column<string>(type: "text", nullable: true),
                    before_snapshot_json = table.Column<string>(type: "jsonb", nullable: true),
                    after_snapshot_json = table.Column<string>(type: "jsonb", nullable: true),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    actor_org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    request_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_log_events", x => x.id);
                    table.ForeignKey(
                        name: "FK_audit_log_events_organisations_actor_org_id",
                        column: x => x.actor_org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_audit_log_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_audit_log_events_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "company_ai_vaults",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vault_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Active"),
                    embedding_model = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "text-embedding-004"),
                    chunking_strategy = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValue: "SemanticMarkdown_512"),
                    token_budget_monthly = table.Column<int>(type: "integer", nullable: false, defaultValue: 1000000),
                    tokens_consumed_current_month = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_company_ai_vaults", x => x.id);
                    table.ForeignKey(
                        name: "FK_company_ai_vaults_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "notification_templates",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    template_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    version_no = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    subject_template = table.Column<string>(type: "text", nullable: true),
                    body_template = table.Column<string>(type: "text", nullable: false),
                    is_published = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_templates", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "notifications",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    recipient_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    body = table.Column<string>(type: "text", nullable: false),
                    deep_link_route = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    is_read = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    read_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_entity_type = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    source_entity_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notifications", x => x.id);
                    table.ForeignKey(
                        name: "FK_notifications_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_notifications_users_recipient_user_id",
                        column: x => x.recipient_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "platform_announcements",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    message = table.Column<string>(type: "text", nullable: false),
                    target_roles = table.Column<string>(type: "jsonb", nullable: false),
                    priority = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false, defaultValue: "Standard"),
                    banner_color = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Orange"),
                    is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    valid_from = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    valid_until = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    created_by_admin_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_platform_announcements", x => x.id);
                    table.ForeignKey(
                        name: "FK_platform_announcements_users_created_by_admin_id",
                        column: x => x.created_by_admin_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "policy_help_docs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    slug = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    title = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    target_portal = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "All"),
                    locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false, defaultValue: "en"),
                    markdown_content = table.Column<string>(type: "text", nullable: false),
                    version = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    is_published = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    last_updated_by_admin_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_policy_help_docs", x => x.id);
                    table.ForeignKey(
                        name: "FK_policy_help_docs_users_last_updated_by_admin_id",
                        column: x => x.last_updated_by_admin_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "verification_requests",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    submitted_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    cida_certificate_file_url = table.Column<string>(type: "text", nullable: false),
                    brn_document_url = table.Column<string>(type: "text", nullable: false),
                    tax_clearance_url = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    assigned_admin_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    checklist_state = table.Column<string>(type: "jsonb", nullable: false),
                    rejection_rationale = table.Column<string>(type: "text", nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_verification_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_verification_requests_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_verification_requests_users_assigned_admin_user_id",
                        column: x => x.assigned_admin_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_verification_requests_users_submitted_by_user_id",
                        column: x => x.submitted_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "company_ai_knowledge_docs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    vault_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    document_title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    file_url = table.Column<string>(type: "text", nullable: true),
                    file_size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    mime_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    doc_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    chunk_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    uploaded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_company_ai_knowledge_docs", x => x.id);
                    table.ForeignKey(
                        name: "FK_company_ai_knowledge_docs_company_ai_vaults_vault_id",
                        column: x => x.vault_id,
                        principalTable: "company_ai_vaults",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_company_ai_knowledge_docs_file_assets_file_asset_id",
                        column: x => x.file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_company_ai_knowledge_docs_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_company_ai_knowledge_docs_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "notification_delivery_attempts",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    notification_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    channel = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    attempt_no = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    provider_message_id = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    last_error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    attempted_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    next_retry_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_notification_delivery_attempts", x => x.id);
                    table.ForeignKey(
                        name: "FK_notification_delivery_attempts_notifications_notification_id",
                        column: x => x.notification_id,
                        principalTable: "notifications",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "verification_decision_history",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    verification_request_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    actor_admin_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    prior_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    result_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    reason = table.Column<string>(type: "text", nullable: true),
                    decided_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_verification_decision_history", x => x.id);
                    table.ForeignKey(
                        name: "FK_verification_decision_history_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_verification_decision_history_users_actor_admin_user_id",
                        column: x => x.actor_admin_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_verification_decision_history_verification_requests_verific~",
                        column: x => x.verification_request_id,
                        principalTable: "verification_requests",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_events_actor_org_id",
                table: "audit_log_events",
                column: "actor_org_id");

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_events_actor_user_id",
                table: "audit_log_events",
                column: "actor_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_events_entity_type_entity_id",
                table: "audit_log_events",
                columns: new[] { "entity_type", "entity_id" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_events_occurred_at",
                table: "audit_log_events",
                column: "occurred_at",
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_events_project_id",
                table: "audit_log_events",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_knowledge_docs_file_asset_id",
                table: "company_ai_knowledge_docs",
                column: "file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_knowledge_docs_org_id",
                table: "company_ai_knowledge_docs",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_knowledge_docs_uploaded_by_user_id",
                table: "company_ai_knowledge_docs",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_knowledge_docs_vault_id",
                table: "company_ai_knowledge_docs",
                column: "vault_id");

            migrationBuilder.CreateIndex(
                name: "IX_company_ai_vaults_org_id",
                table: "company_ai_vaults",
                column: "org_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notification_delivery_attempts_notification_id",
                table: "notification_delivery_attempts",
                column: "notification_id");

            migrationBuilder.CreateIndex(
                name: "IX_notification_templates_template_key_channel_locale_version_~",
                table: "notification_templates",
                columns: new[] { "template_key", "channel", "locale", "version_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_notifications_project_id",
                table: "notifications",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_notifications_recipient_user_id_is_read_created_at",
                table: "notifications",
                columns: new[] { "recipient_user_id", "is_read", "created_at" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_platform_announcements_created_by_admin_id",
                table: "platform_announcements",
                column: "created_by_admin_id");

            migrationBuilder.CreateIndex(
                name: "IX_policy_help_docs_last_updated_by_admin_id",
                table: "policy_help_docs",
                column: "last_updated_by_admin_id");

            migrationBuilder.CreateIndex(
                name: "IX_policy_help_docs_slug_locale_version",
                table: "policy_help_docs",
                columns: new[] { "slug", "locale", "version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_verification_decision_history_actor_admin_user_id",
                table: "verification_decision_history",
                column: "actor_admin_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_verification_decision_history_org_id",
                table: "verification_decision_history",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_verification_decision_history_verification_request_id",
                table: "verification_decision_history",
                column: "verification_request_id");

            migrationBuilder.CreateIndex(
                name: "IX_verification_requests_assigned_admin_user_id",
                table: "verification_requests",
                column: "assigned_admin_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_verification_requests_org_id",
                table: "verification_requests",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_verification_requests_submitted_by_user_id",
                table: "verification_requests",
                column: "submitted_by_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "audit_log_events");

            migrationBuilder.DropTable(
                name: "company_ai_knowledge_docs");

            migrationBuilder.DropTable(
                name: "notification_delivery_attempts");

            migrationBuilder.DropTable(
                name: "notification_templates");

            migrationBuilder.DropTable(
                name: "platform_announcements");

            migrationBuilder.DropTable(
                name: "policy_help_docs");

            migrationBuilder.DropTable(
                name: "verification_decision_history");

            migrationBuilder.DropTable(
                name: "company_ai_vaults");

            migrationBuilder.DropTable(
                name: "notifications");

            migrationBuilder.DropTable(
                name: "verification_requests");
        }
    }
}
