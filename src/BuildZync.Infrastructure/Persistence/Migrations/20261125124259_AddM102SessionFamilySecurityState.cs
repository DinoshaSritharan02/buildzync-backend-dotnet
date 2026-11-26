using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddM102SessionFamilySecurityState : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_auth_sessions_user_id",
                table: "auth_sessions");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "family_expires_at",
                table: "auth_sessions",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "mfa_verified_at",
                table: "auth_sessions",
                type: "timestamptz",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "user_token_version",
                table: "auth_sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE auth_sessions AS session
                SET family_expires_at = session.created_at + CASE
                        WHEN app_user.account_category IN ('PlatformAdmin', 'PLATFORM_ADMIN') THEN INTERVAL '8 hours'
                        ELSE INTERVAL '30 days'
                    END,
                    user_token_version = app_user.token_version
                FROM users AS app_user
                WHERE app_user.id = session.user_id;

                UPDATE auth_sessions
                SET expires_at = LEAST(expires_at, family_expires_at)
                WHERE family_expires_at IS NOT NULL;
                """);

            migrationBuilder.AlterColumn<DateTimeOffset>(
                name: "family_expires_at",
                table: "auth_sessions",
                type: "timestamptz",
                nullable: false,
                oldClrType: typeof(DateTimeOffset),
                oldType: "timestamptz",
                oldNullable: true);

            migrationBuilder.AlterColumn<int>(
                name: "user_token_version",
                table: "auth_sessions",
                type: "integer",
                nullable: false,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_auth_sessions_user_family_absolute_expiry",
                table: "auth_sessions",
                columns: new[] { "user_id", "family_id", "family_expires_at" });

            migrationBuilder.AddCheckConstraint(
                name: "ck_auth_sessions_idle_expiry_within_family",
                table: "auth_sessions",
                sql: "expires_at <= family_expires_at");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_auth_sessions_user_family_absolute_expiry",
                table: "auth_sessions");

            migrationBuilder.DropCheckConstraint(
                name: "ck_auth_sessions_idle_expiry_within_family",
                table: "auth_sessions");

            migrationBuilder.DropColumn(
                name: "family_expires_at",
                table: "auth_sessions");

            migrationBuilder.DropColumn(
                name: "mfa_verified_at",
                table: "auth_sessions");

            migrationBuilder.DropColumn(
                name: "user_token_version",
                table: "auth_sessions");

            migrationBuilder.CreateIndex(
                name: "IX_auth_sessions_user_id",
                table: "auth_sessions",
                column: "user_id");
        }
    }
}
