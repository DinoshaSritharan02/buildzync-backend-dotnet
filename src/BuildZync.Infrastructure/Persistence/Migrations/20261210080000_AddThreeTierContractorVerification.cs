using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddThreeTierContractorVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE organisations
                ADD COLUMN IF NOT EXISTS verification_tier character varying(32) NOT NULL DEFAULT 'None';

                ALTER TABLE organisations
                ADD COLUMN IF NOT EXISTS cida_reg_no character varying(64);

                ALTER TABLE organisations
                ADD COLUMN IF NOT EXISTS cida_specialty character varying(120);

                ALTER TABLE organisations
                ADD COLUMN IF NOT EXISTS cida_expires_at date;

                -- Backfill existing Verified contractors to the appropriate positive trust tier
                UPDATE organisations
                SET
                    verification_tier = CASE
                        WHEN cida_grade IS NOT NULL AND TRIM(cida_grade) <> '' AND LOWER(TRIM(cida_grade)) <> 'pending' THEN 'CidaVerified'
                        WHEN business_reg_no IS NOT NULL AND TRIM(business_reg_no) <> '' AND business_reg_no NOT LIKE 'PENDING-%' THEN 'BusinessVerified'
                        ELSE 'IdentityVerified'
                    END,
                    cida_expires_at = COALESCE(cida_expires_at, verification_expires_at)
                WHERE verification_state = 'Verified'
                  AND (verification_tier IS NULL OR verification_tier = 'None');
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                ALTER TABLE organisations
                DROP COLUMN IF EXISTS cida_expires_at;

                ALTER TABLE organisations
                DROP COLUMN IF EXISTS cida_specialty;

                ALTER TABLE organisations
                DROP COLUMN IF EXISTS cida_reg_no;

                ALTER TABLE organisations
                DROP COLUMN IF EXISTS verification_tier;
                """);
        }
    }
}
