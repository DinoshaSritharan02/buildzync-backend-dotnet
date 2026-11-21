using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAiJobOutputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_feature_configs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    feature_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    enabled = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    provider_model_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    prompt_template_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    embedding_model_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    requests_per_hour = table.Column<int>(type: "integer", nullable: false, defaultValue: 60),
                    token_budget_monthly = table.Column<long>(type: "bigint", nullable: true),
                    review_required = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    retention_days = table.Column<int>(type: "integer", nullable: true),
                    access_policy_json = table.Column<string>(type: "jsonb", nullable: false),
                    config_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    updated_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_feature_configs", x => x.id);
                    table.CheckConstraint("ck_ai_feature_configs_retention_days", "retention_days IS NULL OR retention_days >= 0");
                    table.CheckConstraint("ck_ai_feature_configs_token_budget_monthly", "token_budget_monthly IS NULL OR token_budget_monthly >= 0");
                    table.ForeignKey(
                        name: "FK_ai_feature_configs_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_feature_configs_users_updated_by_user_id",
                        column: x => x.updated_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_job_runs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    requested_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    job_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    config_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    prompt_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    model_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    source_entity_type = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    source_entity_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    output_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    usage_json = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "{}"),
                    error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_job_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_ai_job_runs_ai_feature_configs_config_id",
                        column: x => x.config_id,
                        principalTable: "ai_feature_configs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_job_runs_file_assets_output_file_id",
                        column: x => x.output_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_job_runs_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_job_runs_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_job_runs_users_requested_by_user_id",
                        column: x => x.requested_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_generated_outputs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    job_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    requested_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    feature_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    source_entity_type = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_entity_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    output_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    output_json = table.Column<string>(type: "jsonb", nullable: false),
                    summary_text = table.Column<string>(type: "text", nullable: true),
                    model_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    prompt_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    output_schema_version = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    review_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "PendingReview"),
                    review_required = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_generated_outputs", x => x.id);
                    table.ForeignKey(
                        name: "FK_ai_generated_outputs_ai_job_runs_job_id",
                        column: x => x.job_id,
                        principalTable: "ai_job_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_generated_outputs_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_generated_outputs_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_generated_outputs_users_requested_by_user_id",
                        column: x => x.requested_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_voice_transcripts",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    job_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    speaker_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    audio_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    draft_daily_report_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    input_locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    detected_locale = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: true),
                    raw_transcript = table.Column<string>(type: "text", nullable: false),
                    corrected_transcript = table.Column<string>(type: "text", nullable: true),
                    structured_report_draft_json = table.Column<string>(type: "jsonb", nullable: false),
                    review_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Draft"),
                    consent_recorded_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    supervisor_confirmed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    audio_retention_until = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_voice_transcripts", x => x.id);
                    table.ForeignKey(
                        name: "FK_ai_voice_transcripts_ai_job_runs_job_id",
                        column: x => x.job_id,
                        principalTable: "ai_job_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_voice_transcripts_daily_site_reports_draft_daily_report_~",
                        column: x => x.draft_daily_report_id,
                        principalTable: "daily_site_reports",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_voice_transcripts_file_assets_audio_file_id",
                        column: x => x.audio_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_voice_transcripts_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_voice_transcripts_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_voice_transcripts_users_speaker_user_id",
                        column: x => x.speaker_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_detection_events",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    job_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    output_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_chat_message_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_daily_report_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    source_task_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    detected_change_summary = table.Column<string>(type: "text", nullable: false),
                    impact_hint_json = table.Column<string>(type: "jsonb", nullable: false),
                    confidence = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                    review_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "NeedsPMReview"),
                    reviewed_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    review_reason = table.Column<string>(type: "text", nullable: true),
                    linked_variation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_detection_events", x => x.id);
                    table.CheckConstraint("ck_ai_detection_events_confidence", "confidence IS NULL OR (confidence >= 0 AND confidence <= 1)");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_ai_generated_outputs_output_id",
                        column: x => x.output_id,
                        principalTable: "ai_generated_outputs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_ai_job_runs_job_id",
                        column: x => x.job_id,
                        principalTable: "ai_job_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_daily_site_reports_source_daily_report_~",
                        column: x => x.source_daily_report_id,
                        principalTable: "daily_site_reports",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_project_chat_messages_source_chat_messa~",
                        column: x => x.source_chat_message_id,
                        principalTable: "project_chat_messages",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_project_tasks_source_task_id",
                        column: x => x.source_task_id,
                        principalTable: "project_tasks",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_users_reviewed_by_user_id",
                        column: x => x.reviewed_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_detection_events_variation_requests_linked_variation_id",
                        column: x => x.linked_variation_id,
                        principalTable: "variation_requests",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_feedback_records",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    output_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reviewer_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    decision = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    feedback_category = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    feedback_text = table.Column<string>(type: "text", nullable: true),
                    revised_payload_json = table.Column<string>(type: "jsonb", nullable: true),
                    adopted_domain_type = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: true),
                    adopted_domain_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    reviewed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_feedback_records", x => x.id);
                    table.ForeignKey(
                        name: "FK_ai_feedback_records_ai_generated_outputs_output_id",
                        column: x => x.output_id,
                        principalTable: "ai_generated_outputs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_feedback_records_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_feedback_records_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_feedback_records_users_reviewer_user_id",
                        column: x => x.reviewer_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_prediction_snapshots",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    job_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    output_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    prediction_type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    as_of_date = table.Column<DateOnly>(type: "date", nullable: false),
                    horizon_days = table.Column<int>(type: "integer", nullable: false),
                    baseline_contract_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    forecast_total_cost_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    forecast_overrun_minor_units = table.Column<long>(type: "bigint", nullable: true),
                    baseline_completion_date = table.Column<DateOnly>(type: "date", nullable: true),
                    forecast_completion_date = table.Column<DateOnly>(type: "date", nullable: true),
                    forecast_delay_days = table.Column<int>(type: "integer", nullable: true),
                    risk_probability = table.Column<decimal>(type: "numeric(5,4)", precision: 5, scale: 4, nullable: true),
                    input_snapshot_hash = table.Column<string>(type: "char(64)", maxLength: 64, nullable: false),
                    assumptions_json = table.Column<string>(type: "jsonb", nullable: false),
                    risk_drivers_json = table.Column<string>(type: "jsonb", nullable: false),
                    review_state = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Advisory"),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_prediction_snapshots", x => x.id);
                    table.CheckConstraint("ck_ai_prediction_snapshots_horizon_days", "horizon_days > 0");
                    table.CheckConstraint("ck_ai_prediction_snapshots_risk_probability", "risk_probability IS NULL OR (risk_probability >= 0 AND risk_probability <= 1)");
                    table.ForeignKey(
                        name: "FK_ai_prediction_snapshots_ai_generated_outputs_output_id",
                        column: x => x.output_id,
                        principalTable: "ai_generated_outputs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_prediction_snapshots_ai_job_runs_job_id",
                        column: x => x.job_id,
                        principalTable: "ai_job_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_prediction_snapshots_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_prediction_snapshots_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_job_id",
                table: "ai_detection_events",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_linked_variation_id",
                table: "ai_detection_events",
                column: "linked_variation_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_org_id",
                table: "ai_detection_events",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_output_id",
                table: "ai_detection_events",
                column: "output_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_project_id_review_state_created_at",
                table: "ai_detection_events",
                columns: new[] { "project_id", "review_state", "created_at" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_reviewed_by_user_id",
                table: "ai_detection_events",
                column: "reviewed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_source_chat_message_id",
                table: "ai_detection_events",
                column: "source_chat_message_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_source_daily_report_id",
                table: "ai_detection_events",
                column: "source_daily_report_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_detection_events_source_task_id",
                table: "ai_detection_events",
                column: "source_task_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_feature_configs_feature_code",
                table: "ai_feature_configs",
                column: "feature_code",
                unique: true,
                filter: "org_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ai_feature_configs_org_id_feature_code",
                table: "ai_feature_configs",
                columns: new[] { "org_id", "feature_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ai_feature_configs_updated_by_user_id",
                table: "ai_feature_configs",
                column: "updated_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_feedback_records_org_id",
                table: "ai_feedback_records",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_feedback_records_output_id_reviewed_at",
                table: "ai_feedback_records",
                columns: new[] { "output_id", "reviewed_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ai_feedback_records_project_id",
                table: "ai_feedback_records",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_feedback_records_reviewer_user_id",
                table: "ai_feedback_records",
                column: "reviewer_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_generated_outputs_job_id",
                table: "ai_generated_outputs",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_generated_outputs_org_id",
                table: "ai_generated_outputs",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_generated_outputs_project_id_feature_code_created_at",
                table: "ai_generated_outputs",
                columns: new[] { "project_id", "feature_code", "created_at" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ai_generated_outputs_requested_by_user_id",
                table: "ai_generated_outputs",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_job_runs_config_id",
                table: "ai_job_runs",
                column: "config_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_job_runs_org_id",
                table: "ai_job_runs",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_job_runs_output_file_id",
                table: "ai_job_runs",
                column: "output_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_job_runs_project_id",
                table: "ai_job_runs",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_job_runs_requested_by_user_id",
                table: "ai_job_runs",
                column: "requested_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_prediction_snapshots_job_id",
                table: "ai_prediction_snapshots",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_prediction_snapshots_org_id",
                table: "ai_prediction_snapshots",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_prediction_snapshots_output_id",
                table: "ai_prediction_snapshots",
                column: "output_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_prediction_snapshots_project_id_prediction_type_as_of_da~",
                table: "ai_prediction_snapshots",
                columns: new[] { "project_id", "prediction_type", "as_of_date" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ai_voice_transcripts_audio_file_id",
                table: "ai_voice_transcripts",
                column: "audio_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_voice_transcripts_draft_daily_report_id",
                table: "ai_voice_transcripts",
                column: "draft_daily_report_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_voice_transcripts_job_id",
                table: "ai_voice_transcripts",
                column: "job_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_voice_transcripts_org_id",
                table: "ai_voice_transcripts",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_voice_transcripts_project_id_created_at",
                table: "ai_voice_transcripts",
                columns: new[] { "project_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "IX_ai_voice_transcripts_speaker_user_id",
                table: "ai_voice_transcripts",
                column: "speaker_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_detection_events");

            migrationBuilder.DropTable(
                name: "ai_feedback_records");

            migrationBuilder.DropTable(
                name: "ai_prediction_snapshots");

            migrationBuilder.DropTable(
                name: "ai_voice_transcripts");

            migrationBuilder.DropTable(
                name: "ai_generated_outputs");

            migrationBuilder.DropTable(
                name: "ai_job_runs");

            migrationBuilder.DropTable(
                name: "ai_feature_configs");
        }
    }
}
