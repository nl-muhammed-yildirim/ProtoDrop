using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCollectionFieldSetup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // backfills existing rows to the FR-025-1 defaults; the EF model has no default (US-025-03)
            migrationBuilder.AddColumn<bool>(
                name: "RequireEmail",
                table: "Collection",
                type: "BIT",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "RequireFiles",
                table: "Collection",
                type: "BIT",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireName",
                table: "Collection",
                type: "BIT",
                nullable: false,
                defaultValue: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "RequireEmail",
                table: "Collection");

            migrationBuilder.DropColumn(
                name: "RequireFiles",
                table: "Collection");

            migrationBuilder.DropColumn(
                name: "RequireName",
                table: "Collection");
        }
    }
}
