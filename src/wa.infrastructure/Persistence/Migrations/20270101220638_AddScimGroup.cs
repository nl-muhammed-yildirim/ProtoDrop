using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScimGroup : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ScimGroup",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "NVARCHAR(256)", nullable: false),
                    ExternalId = table.Column<string>(type: "NVARCHAR(256)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScimGroup", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SG_Org",
                        column: x => x.OrganizationId,
                        principalTable: "Organization",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "ScimGroupMember",
                columns: table => new
                {
                    ScimGroupId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ScimUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScimGroupMember", x => new { x.ScimGroupId, x.ScimUserId });
                    table.ForeignKey(
                        name: "FK_SGM_SG",
                        column: x => x.ScimGroupId,
                        principalTable: "ScimGroup",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_SGM_ScimUser",
                        column: x => x.ScimUserId,
                        principalTable: "ScimUser",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "UQ_ScimGroup_Org_Name",
                table: "ScimGroup",
                columns: new[] { "OrganizationId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ScimGroupMember_ScimUserId",
                table: "ScimGroupMember",
                column: "ScimUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScimGroupMember");

            migrationBuilder.DropTable(
                name: "ScimGroup");
        }
    }
}
