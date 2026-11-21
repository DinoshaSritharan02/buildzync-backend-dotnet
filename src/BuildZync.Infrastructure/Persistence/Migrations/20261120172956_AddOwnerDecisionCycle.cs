using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOwnerDecisionCycle : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "decision_options",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    decision_item_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    option_name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    brand = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    supplier_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
                    unit_cost_impact_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    image_url = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    is_recommended = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    is_selected = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_decision_options", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "owner_decision_items",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    decision_code = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    title = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    description = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    due_date = table.Column<DateOnly>(type: "date", nullable: false),
                    status = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false, defaultValue: "Pending"),
                    selected_option_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    owner_choice_note = table.Column<string>(type: "text", nullable: true),
                    decision_made_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    cost_impact_minor_units = table.Column<long>(type: "bigint", nullable: false, defaultValue: 0L),
                    time_impact_days = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    row_version = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_owner_decision_items", x => x.id);
                    table.ForeignKey(
                        name: "FK_owner_decision_items_decision_options_selected_option_id",
                        column: x => x.selected_option_id,
                        principalTable: "decision_options",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_owner_decision_items_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_material_requests_linked_decision_id",
                table: "material_requests",
                column: "linked_decision_id");

            migrationBuilder.CreateIndex(
                name: "IX_decision_options_decision_item_id",
                table: "decision_options",
                column: "decision_item_id");

            migrationBuilder.CreateIndex(
                name: "IX_owner_decision_items_project_id",
                table: "owner_decision_items",
                column: "project_id");

            migrationBuilder.CreateIndex(
                name: "IX_owner_decision_items_selected_option_id",
                table: "owner_decision_items",
                column: "selected_option_id");

            migrationBuilder.AddForeignKey(
                name: "FK_material_requests_owner_decision_items_linked_decision_id",
                table: "material_requests",
                column: "linked_decision_id",
                principalTable: "owner_decision_items",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "FK_decision_options_owner_decision_items_decision_item_id",
                table: "decision_options",
                column: "decision_item_id",
                principalTable: "owner_decision_items",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_material_requests_owner_decision_items_linked_decision_id",
                table: "material_requests");

            migrationBuilder.DropForeignKey(
                name: "FK_decision_options_owner_decision_items_decision_item_id",
                table: "decision_options");

            migrationBuilder.DropTable(
                name: "owner_decision_items");

            migrationBuilder.DropTable(
                name: "decision_options");

            migrationBuilder.DropIndex(
                name: "IX_material_requests_linked_decision_id",
                table: "material_requests");
        }
    }
}
