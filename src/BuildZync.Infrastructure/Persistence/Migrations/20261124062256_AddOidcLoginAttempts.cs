using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOidcLoginAttempts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "oidc_login_attempts",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    state_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    nonce_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    audience = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    client_platform = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    requested_category = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    code_challenge = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false),
                    consumed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    proof_fingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: true),
                    verified_issuer = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    verified_subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    verified_email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    email_verified_at_proof = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    onboarding_ticket_hash = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: true),
                    ticket_expires_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    ticket_redeemed_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_oidc_login_attempts", x => x.id);
                    table.CheckConstraint("ck_oidc_login_attempts_category", "requested_category IN ('OWNER', 'CONTRACTOR_PM')");
                    table.CheckConstraint("ck_oidc_login_attempts_consumed_state", "(consumed_at IS NULL AND proof_fingerprint IS NULL AND verified_issuer IS NULL AND verified_subject IS NULL) OR (consumed_at IS NOT NULL AND proof_fingerprint IS NOT NULL AND verified_issuer IS NOT NULL AND verified_subject IS NOT NULL AND consumed_at <= expires_at)");
                    table.CheckConstraint("ck_oidc_login_attempts_platform", "client_platform IN ('FlutterOwner', 'AngularContractor')");
                    table.CheckConstraint("ck_oidc_login_attempts_ticket_state", "(onboarding_ticket_hash IS NULL AND ticket_expires_at IS NULL AND ticket_redeemed_at IS NULL) OR (consumed_at IS NOT NULL AND onboarding_ticket_hash IS NOT NULL AND ticket_expires_at IS NOT NULL AND ticket_expires_at >= consumed_at AND (ticket_redeemed_at IS NULL OR (ticket_redeemed_at >= consumed_at AND ticket_redeemed_at <= ticket_expires_at)))");
                });

            migrationBuilder.CreateIndex(
                name: "ix_oidc_login_attempts_expires_at",
                table: "oidc_login_attempts",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_login_attempts_onboarding_ticket_hash",
                table: "oidc_login_attempts",
                column: "onboarding_ticket_hash",
                unique: true,
                filter: "onboarding_ticket_hash IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_login_attempts_proof_fingerprint",
                table: "oidc_login_attempts",
                column: "proof_fingerprint",
                unique: true,
                filter: "proof_fingerprint IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_oidc_login_attempts_ticket_expires_at",
                table: "oidc_login_attempts",
                column: "ticket_expires_at",
                filter: "ticket_expires_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "oidc_login_attempts");
        }
    }
}
