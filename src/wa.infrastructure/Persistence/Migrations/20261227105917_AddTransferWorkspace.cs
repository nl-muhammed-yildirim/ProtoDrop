using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransferWorkspace : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "WorkspaceId",
                table: "Transfer",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Transfer_WS",
                table: "Transfer",
                columns: new[] { "WorkspaceId", "Status", "CreatedAtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.AddForeignKey(
                name: "FK_T_WS",
                table: "Transfer",
                column: "WorkspaceId",
                principalTable: "Workspace",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_T_WS",
                table: "Transfer");

            migrationBuilder.DropIndex(
                name: "IX_Transfer_WS",
                table: "Transfer");

            migrationBuilder.DropColumn(
                name: "WorkspaceId",
                table: "Transfer");
        }
    }
}
