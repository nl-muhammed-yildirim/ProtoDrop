using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDocument : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Document",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OwnerAppUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Title = table.Column<string>(type: "NVARCHAR(80)", nullable: false),
                    LinkId = table.Column<string>(type: "CHAR(8)", nullable: false),
                    SourceBlobRefId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PdfBlobRefId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<byte>(type: "TINYINT", nullable: false, comment: "0 Draft, 1 Sending, 2 Signed, 3 Completed, 4 Voided"),
                    SequenceIndex = table.Column<int>(type: "int", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Document", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Document_Owner",
                        column: x => x.OwnerAppUserId,
                        principalTable: "AppUser",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Document_Pdf",
                        column: x => x.PdfBlobRefId,
                        principalTable: "BlobRef",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Document_Source",
                        column: x => x.SourceBlobRefId,
                        principalTable: "BlobRef",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "DocumentRecipient",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Address = table.Column<string>(type: "NVARCHAR(320)", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<byte>(type: "TINYINT", nullable: false, comment: "0 Pending, 1 Signed, 2 Declined"),
                    SignedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DocumentRecipient", x => x.Id);
                    table.CheckConstraint("CK_DocumentRecipient_Order", "[Order] >= 1");
                    table.ForeignKey(
                        name: "FK_DocumentRecipient_Document",
                        column: x => x.DocumentId,
                        principalTable: "Document",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "Plan",
                keyColumn: "Id",
                keyValue: new Guid("11111111-0000-4000-8000-000000000001"),
                column: "FeaturesJson",
                value: "{\"ads\":true,\"scheduling\":false,\"analytics\":false,\"branding\":false,\"sso_scim\":false,\"collect\":false,\"albums\":false,\"sign\":false}");

            migrationBuilder.UpdateData(
                table: "Plan",
                keyColumn: "Id",
                keyValue: new Guid("11111111-0000-4000-8000-000000000002"),
                column: "FeaturesJson",
                value: "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":false,\"collect\":true,\"albums\":true,\"sign\":true}");

            migrationBuilder.UpdateData(
                table: "Plan",
                keyColumn: "Id",
                keyValue: new Guid("11111111-0000-4000-8000-000000000003"),
                column: "FeaturesJson",
                value: "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":true,\"collect\":true,\"albums\":true,\"sign\":true}");

            migrationBuilder.CreateIndex(
                name: "IX_Document_Owner",
                table: "Document",
                columns: new[] { "OwnerAppUserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UQ_Document_LinkId",
                table: "Document",
                column: "LinkId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UQ_DocumentRecipient_Order",
                table: "DocumentRecipient",
                columns: new[] { "DocumentId", "Order" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DocumentRecipient");

            migrationBuilder.DropTable(
                name: "Document");

            migrationBuilder.UpdateData(
                table: "Plan",
                keyColumn: "Id",
                keyValue: new Guid("11111111-0000-4000-8000-000000000001"),
                column: "FeaturesJson",
                value: "{\"ads\":true,\"scheduling\":false,\"analytics\":false,\"branding\":false,\"sso_scim\":false,\"collect\":false,\"albums\":false}");

            migrationBuilder.UpdateData(
                table: "Plan",
                keyColumn: "Id",
                keyValue: new Guid("11111111-0000-4000-8000-000000000002"),
                column: "FeaturesJson",
                value: "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":false,\"collect\":true,\"albums\":true}");

            migrationBuilder.UpdateData(
                table: "Plan",
                keyColumn: "Id",
                keyValue: new Guid("11111111-0000-4000-8000-000000000003"),
                column: "FeaturesJson",
                value: "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":true,\"collect\":true,\"albums\":true}");
        }
    }
}
