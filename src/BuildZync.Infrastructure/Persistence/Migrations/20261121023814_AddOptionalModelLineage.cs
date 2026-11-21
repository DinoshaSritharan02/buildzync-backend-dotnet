using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOptionalModelLineage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ai_dataset_snapshots",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    dataset_kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    source_manifest_json = table.Column<string>(type: "jsonb", nullable: false),
                    feature_schema_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    record_count = table.Column<int>(type: "integer", nullable: false),
                    label_definition = table.Column<string>(type: "text", nullable: false),
                    consent_policy_ref = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    manifest_sha256 = table.Column<string>(type: "char(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    retention_until = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_dataset_snapshots", x => x.id);
                    table.CheckConstraint("ck_ai_dataset_snapshots_record_count", "record_count >= 0");
                    table.ForeignKey(
                        name: "FK_ai_dataset_snapshots_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_dataset_snapshots_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_training_runs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    dataset_snapshot_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    feature_code = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    training_framework = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "ML.NET"),
                    algorithm_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    hyperparameters_json = table.Column<string>(type: "jsonb", nullable: false),
                    started_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    started_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    metrics_json = table.Column<string>(type: "jsonb", nullable: false),
                    evaluation_protocol_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    artifact_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    error_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_training_runs", x => x.id);
                    table.ForeignKey(
                        name: "FK_ai_training_runs_ai_dataset_snapshots_dataset_snapshot_id",
                        column: x => x.dataset_snapshot_id,
                        principalTable: "ai_dataset_snapshots",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_training_runs_file_assets_artifact_file_id",
                        column: x => x.artifact_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_training_runs_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_training_runs_users_started_by_user_id",
                        column: x => x.started_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "ai_model_versions",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    training_run_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    model_key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    model_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    artifact_file_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    artifact_sha256 = table.Column<string>(type: "char(64)", maxLength: 64, nullable: false),
                    feature_schema_version = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    evaluation_summary_json = table.Column<string>(type: "jsonb", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Candidate"),
                    approved_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    deployed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ai_model_versions", x => x.id);
                    table.ForeignKey(
                        name: "FK_ai_model_versions_ai_training_runs_training_run_id",
                        column: x => x.training_run_id,
                        principalTable: "ai_training_runs",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_model_versions_file_assets_artifact_file_id",
                        column: x => x.artifact_file_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_model_versions_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_ai_model_versions_users_approved_by_user_id",
                        column: x => x.approved_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ai_dataset_snapshots_created_by_user_id",
                table: "ai_dataset_snapshots",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_dataset_snapshots_org_id",
                table: "ai_dataset_snapshots",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_model_versions_approved_by_user_id",
                table: "ai_model_versions",
                column: "approved_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_model_versions_artifact_file_id",
                table: "ai_model_versions",
                column: "artifact_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_model_versions_model_key_model_version",
                table: "ai_model_versions",
                columns: new[] { "model_key", "model_version" },
                unique: true,
                filter: "org_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ai_model_versions_org_id_model_key_model_version",
                table: "ai_model_versions",
                columns: new[] { "org_id", "model_key", "model_version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ai_model_versions_training_run_id",
                table: "ai_model_versions",
                column: "training_run_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_training_runs_artifact_file_id",
                table: "ai_training_runs",
                column: "artifact_file_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_training_runs_dataset_snapshot_id",
                table: "ai_training_runs",
                column: "dataset_snapshot_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_training_runs_org_id",
                table: "ai_training_runs",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_ai_training_runs_started_by_user_id",
                table: "ai_training_runs",
                column: "started_by_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ai_model_versions");

            migrationBuilder.DropTable(
                name: "ai_training_runs");

            migrationBuilder.DropTable(
                name: "ai_dataset_snapshots");
        }
    }
}
