using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrgInvite : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OrganizationId",
                table: "AuthToken",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuthToken_Org_Email",
                table: "AuthToken",
                columns: new[] { "OrganizationId", "Email" });

            migrationBuilder.AddForeignKey(
                name: "FK_AuthToken_Org",
                table: "AuthToken",
                column: "OrganizationId",
                principalTable: "Organization",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AuthToken_Org",
                table: "AuthToken");

            migrationBuilder.DropIndex(
                name: "IX_AuthToken_Org_Email",
                table: "AuthToken");

            migrationBuilder.DropColumn(
                name: "OrganizationId",
                table: "AuthToken");
        }
    }
}
