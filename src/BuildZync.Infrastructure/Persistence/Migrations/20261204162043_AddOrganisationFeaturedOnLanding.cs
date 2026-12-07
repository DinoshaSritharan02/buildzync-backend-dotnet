using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BuildZync.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganisationFeaturedOnLanding : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "featured_on_landing",
                table: "organisations",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "featured_on_landing",
                table: "organisations");
        }
    }
}
