using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddScimUser : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "DeprovisionedAtUtc",
                table: "AppUser",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<byte>(
                name: "ProvisioningSource",
                table: "AppUser",
                type: "TINYINT",
                nullable: true,
                comment: "NULL local, 1 sso-jit, 2 scim");

            migrationBuilder.CreateTable(
                name: "ScimUser",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserName = table.Column<string>(type: "VARCHAR(320)", nullable: false),
                    ExternalId = table.Column<string>(type: "NVARCHAR(256)", nullable: true),
                    DisplayName = table.Column<string>(type: "NVARCHAR(256)", nullable: true),
                    GivenName = table.Column<string>(type: "NVARCHAR(128)", nullable: true),
                    FamilyName = table.Column<string>(type: "NVARCHAR(128)", nullable: true),
                    WorkEmail = table.Column<string>(type: "VARCHAR(320)", nullable: true),
                    Active = table.Column<bool>(type: "bit", nullable: false),
                    AppUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Ownership = table.Column<byte>(type: "TINYINT", nullable: false, comment: "1 created, 2 pending, 3 linked"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ScimUser", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SU_Org",
                        column: x => x.OrganizationId,
                        principalTable: "Organization",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_SU_User",
                        column: x => x.AppUserId,
                        principalTable: "AppUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScimUser_Org_Ext",
                table: "ScimUser",
                columns: new[] { "OrganizationId", "ExternalId" });

            migrationBuilder.CreateIndex(
                name: "IX_ScimUser_User",
                table: "ScimUser",
                column: "AppUserId");

            migrationBuilder.CreateIndex(
                name: "UQ_ScimUser_Org_UserName",
                table: "ScimUser",
                columns: new[] { "OrganizationId", "UserName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ScimUser");

            migrationBuilder.DropColumn(
                name: "DeprovisionedAtUtc",
                table: "AppUser");

            migrationBuilder.DropColumn(
                name: "ProvisioningSource",
                table: "AppUser");
        }
    }
}
