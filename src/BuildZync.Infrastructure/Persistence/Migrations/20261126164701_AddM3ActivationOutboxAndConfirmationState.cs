using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddM3ActivationOutboxAndConfirmationState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "contractor_confirmed_by_user_id",
                table: "agreements",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "owner_confirmed_by_user_id",
                table: "agreements",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "quotation_version",
                table: "agreements",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "updated_at",
                table: "agreements",
                type: "timestamptz",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.CreateTable(
                name: "project_activation_outbox",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    event_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    schema_version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    project_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agreement_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    agreement_version = table.Column<int>(type: "integer", nullable: false),
                    quotation_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    quotation_version = table.Column<int>(type: "integer", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    occurred_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    published_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    delivery_attempts = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_project_activation_outbox", x => x.id);
                    table.ForeignKey(
                        name: "FK_project_activation_outbox_agreements_agreement_id",
                        column: x => x.agreement_id,
                        principalTable: "agreements",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_activation_outbox_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "FK_project_activation_outbox_quotations_quotation_id",
                        column: x => x.quotation_id,
                        principalTable: "quotations",
                        principalColumn: "id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_agreements_contractor_confirmed_by_user_id",
                table: "agreements",
                column: "contractor_confirmed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_agreements_owner_confirmed_by_user_id",
                table: "agreements",
                column: "owner_confirmed_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_activation_outbox_agreement_id",
                table: "project_activation_outbox",
                column: "agreement_id");

            migrationBuilder.CreateIndex(
                name: "IX_project_activation_outbox_event_id",
                table: "project_activation_outbox",
                column: "event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_project_activation_outbox_project_id",
                table: "project_activation_outbox",
                column: "project_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_project_activation_outbox_quotation_id",
                table: "project_activation_outbox",
                column: "quotation_id");

            migrationBuilder.AddForeignKey(
                name: "FK_agreements_users_contractor_confirmed_by_user_id",
                table: "agreements",
                column: "contractor_confirmed_by_user_id",
                principalTable: "users",
                principalColumn: "id");

            migrationBuilder.AddForeignKey(
                name: "FK_agreements_users_owner_confirmed_by_user_id",
                table: "agreements",
                column: "owner_confirmed_by_user_id",
                principalTable: "users",
                principalColumn: "id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_agreements_users_contractor_confirmed_by_user_id",
                table: "agreements");

            migrationBuilder.DropForeignKey(
                name: "FK_agreements_users_owner_confirmed_by_user_id",
                table: "agreements");

            migrationBuilder.DropTable(
                name: "project_activation_outbox");

            migrationBuilder.DropIndex(
                name: "IX_agreements_contractor_confirmed_by_user_id",
                table: "agreements");

            migrationBuilder.DropIndex(
                name: "IX_agreements_owner_confirmed_by_user_id",
                table: "agreements");

            migrationBuilder.DropColumn(
                name: "contractor_confirmed_by_user_id",
                table: "agreements");

            migrationBuilder.DropColumn(
                name: "owner_confirmed_by_user_id",
                table: "agreements");

            migrationBuilder.DropColumn(
                name: "quotation_version",
                table: "agreements");

            migrationBuilder.DropColumn(
                name: "updated_at",
                table: "agreements");
        }
    }
}
