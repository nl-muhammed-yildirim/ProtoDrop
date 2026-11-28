using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCollectionEntry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "UQ_FileItem_T_B",
                table: "FileItem");

            migrationBuilder.AlterColumn<Guid>(
                name: "TransferId",
                table: "FileItem",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "CollectionEntryId",
                table: "FileItem",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CollectionEntry",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CollectionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SenderName = table.Column<string>(type: "NVARCHAR(100)", nullable: true),
                    SenderEmail = table.Column<string>(type: "VARCHAR(320)", nullable: true),
                    SizeBytes = table.Column<long>(type: "BIGINT", nullable: false),
                    FileCount = table.Column<int>(type: "INT", nullable: false),
                    Status = table.Column<byte>(type: "TINYINT", nullable: false, comment: "0 Received,1 Accepted,2 Declined,3 Done"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DoneAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CollectionEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CollectionEntry_Collection",
                        column: x => x.CollectionId,
                        principalTable: "Collection",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_FileItem_CE",
                table: "FileItem",
                columns: new[] { "CollectionEntryId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "UQ_FileItem_T_B",
                table: "FileItem",
                columns: new[] { "TransferId", "BlobRefId" },
                unique: true,
                filter: "[TransferId] IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "CK_FileItem_Parent",
                table: "FileItem",
                sql: "([TransferId] IS NOT NULL AND [CollectionEntryId] IS NULL) OR ([TransferId] IS NULL AND [CollectionEntryId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_CollectionEntry_Collection",
                table: "CollectionEntry",
                columns: new[] { "CollectionId", "CreatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_FileItem_CE",
                table: "FileItem",
                column: "CollectionEntryId",
                principalTable: "CollectionEntry",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Forward-only in practice: once collection entries exist, their FileItem rows have a NULL TransferId and the NOT NULL restore below fails (US-026-01).
            migrationBuilder.DropForeignKey(
                name: "FK_FileItem_CE",
                table: "FileItem");

            migrationBuilder.DropTable(
                name: "CollectionEntry");

            migrationBuilder.DropIndex(
                name: "IX_FileItem_CE",
                table: "FileItem");

            migrationBuilder.DropIndex(
                name: "UQ_FileItem_T_B",
                table: "FileItem");

            migrationBuilder.DropCheckConstraint(
                name: "CK_FileItem_Parent",
                table: "FileItem");

            migrationBuilder.DropColumn(
                name: "CollectionEntryId",
                table: "FileItem");

            migrationBuilder.AlterColumn<Guid>(
                name: "TransferId",
                table: "FileItem",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "UQ_FileItem_T_B",
                table: "FileItem",
                columns: new[] { "TransferId", "BlobRefId" },
                unique: true);
        }
    }
}
