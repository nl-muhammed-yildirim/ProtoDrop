using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganizationScimSecret : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ScimLastRejectedAtUtc",
                table: "Organization",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScimLastSyncAtUtc",
                table: "Organization",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ScimPreviousSecretExpiresAtUtc",
                table: "Organization",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ScimPreviousSecretHash",
                table: "Organization",
                type: "binary(32)",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "ScimSecretHash",
                table: "Organization",
                type: "binary(32)",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ScimLastRejectedAtUtc",
                table: "Organization");

            migrationBuilder.DropColumn(
                name: "ScimLastSyncAtUtc",
                table: "Organization");

            migrationBuilder.DropColumn(
                name: "ScimPreviousSecretExpiresAtUtc",
                table: "Organization");

            migrationBuilder.DropColumn(
                name: "ScimPreviousSecretHash",
                table: "Organization");

            migrationBuilder.DropColumn(
                name: "ScimSecretHash",
                table: "Organization");
        }
    }
}
