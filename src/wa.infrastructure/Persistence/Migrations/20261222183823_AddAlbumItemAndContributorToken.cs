using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAlbumItemAndContributorToken : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlbumItem",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AlbumId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BlobRefId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OriginalName = table.Column<string>(type: "NVARCHAR(500)", nullable: false),
                    SizeBytes = table.Column<long>(type: "BIGINT", nullable: false),
                    ContentType = table.Column<string>(type: "VARCHAR(200)", nullable: true),
                    ContributorName = table.Column<string>(type: "NVARCHAR(100)", nullable: true),
                    SortOrder = table.Column<int>(type: "int", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlbumItem", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlbumItem_Album",
                        column: x => x.AlbumId,
                        principalTable: "Album",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_AlbumItem_B",
                        column: x => x.BlobRefId,
                        principalTable: "BlobRef",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ContributorToken",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AlbumId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "NVARCHAR(100)", nullable: true),
                    ExpiresAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    RevokedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContributorToken", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ContributorToken_Album",
                        column: x => x.AlbumId,
                        principalTable: "Album",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_AlbumItem_Album",
                table: "AlbumItem",
                columns: new[] { "AlbumId", "SortOrder" });

            migrationBuilder.CreateIndex(
                name: "IX_AlbumItem_B",
                table: "AlbumItem",
                column: "BlobRefId");

            migrationBuilder.CreateIndex(
                name: "IX_ContributorToken_Album",
                table: "ContributorToken",
                column: "AlbumId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlbumItem");

            migrationBuilder.DropTable(
                name: "ContributorToken");
        }
    }
}
