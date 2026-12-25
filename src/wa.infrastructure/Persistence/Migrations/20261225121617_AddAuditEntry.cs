using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditEntry : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuditEntry",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    DocumentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<byte>(type: "TINYINT", nullable: false, comment: "0 Viewed, 1 Signed, 2 Declined, 3 Voided"),
                    ActorEmail = table.Column<string>(type: "VARCHAR(320)", nullable: true),
                    IpHash = table.Column<string>(type: "VARCHAR(64)", nullable: true),
                    UserAgentFamily = table.Column<string>(type: "VARCHAR(64)", nullable: true),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    MetaJson = table.Column<string>(type: "NVARCHAR(MAX)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Audit_Doc",
                        column: x => x.DocumentId,
                        principalTable: "Document",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Audit_Doc",
                table: "AuditEntry",
                columns: new[] { "DocumentId", "AtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuditEntry");
        }
    }
}
