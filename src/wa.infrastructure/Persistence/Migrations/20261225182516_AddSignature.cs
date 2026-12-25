using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSignature : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Signature",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentRecipientId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Method = table.Column<byte>(type: "TINYINT", nullable: false, comment: "0 Draw, 1 Type, 2 Upload"),
                    SigBlobRefId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PageNumber = table.Column<int>(type: "INT", nullable: false, defaultValue: 1),
                    SignedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Signature", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Sig_Blob",
                        column: x => x.SigBlobRefId,
                        principalTable: "BlobRef",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Sig_Recip",
                        column: x => x.DocumentRecipientId,
                        principalTable: "DocumentRecipient",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UQ_Signature_Recipient",
                table: "Signature",
                column: "DocumentRecipientId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Signature");
        }
    }
}
