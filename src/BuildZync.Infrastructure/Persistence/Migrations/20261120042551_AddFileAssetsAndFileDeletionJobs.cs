using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddFileAssetsAndFileDeletionJobs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "file_assets",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    org_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    uploaded_by_user_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    object_key = table.Column<string>(type: "text", nullable: false),
                    mime_type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    size_bytes = table.Column<long>(type: "bigint", nullable: false),
                    sha256 = table.Column<string>(type: "char(64)", maxLength: 64, nullable: false),
                    access_class = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    storage_state = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_file_assets", x => x.id);
                    table.CheckConstraint("ck_file_assets_size_bytes", "size_bytes >= 0");
                    table.ForeignKey(
                        name: "FK_file_assets_organisations_org_id",
                        column: x => x.org_id,
                        principalTable: "organisations",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_file_assets_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_file_assets_users_uploaded_by_user_id",
                        column: x => x.uploaded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id");
                });

            migrationBuilder.CreateTable(
                name: "file_deletion_jobs",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    file_asset_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    reason = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    attempt_count = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    last_error_code = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    queued_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_file_deletion_jobs", x => x.id);
                    table.ForeignKey(
                        name: "FK_file_deletion_jobs_file_assets_file_asset_id",
                        column: x => x.file_asset_id,
                        principalTable: "file_assets",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_file_assets_object_key",
                table: "file_assets",
                column: "object_key",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_file_assets_org_id",
                table: "file_assets",
                column: "org_id");

            migrationBuilder.CreateIndex(
                name: "IX_file_assets_project_id",
                table: "file_assets",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_file_assets_uploaded_by_user_id",
                table: "file_assets",
                column: "uploaded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_file_deletion_jobs_file_asset_id",
                table: "file_deletion_jobs",
                column: "file_asset_id");

            migrationBuilder.CreateIndex(
                name: "IX_file_deletion_jobs_status_queued_at",
                table: "file_deletion_jobs",
                columns: new[] { "status", "queued_at" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "file_deletion_jobs");

            migrationBuilder.DropTable(
                name: "file_assets");
        }
    }
}
