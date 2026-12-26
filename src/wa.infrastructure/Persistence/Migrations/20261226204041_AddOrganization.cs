using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOrganization : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PrimaryOrgId",
                table: "AppUser",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Organization",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Slug = table.Column<string>(type: "VARCHAR(32)", nullable: false),
                    Name = table.Column<string>(type: "NVARCHAR(80)", nullable: false),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Region = table.Column<string>(type: "VARCHAR(16)", nullable: false, defaultValue: "westeurope")
                        .Annotation("Relational:DefaultConstraintName", "DF_Org_Region"),
                    Subdomain = table.Column<string>(type: "VARCHAR(64)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Org", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Org_Plan",
                        column: x => x.PlanId,
                        principalTable: "Plan",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrgAuditEntry",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorAppUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorEmail = table.Column<string>(type: "VARCHAR(320)", nullable: true),
                    Action = table.Column<string>(type: "VARCHAR(64)", nullable: false),
                    EntityType = table.Column<string>(type: "VARCHAR(64)", nullable: false),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    IpHash = table.Column<string>(type: "VARCHAR(64)", nullable: true),
                    AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    DetailsJson = table.Column<string>(type: "NVARCHAR(MAX)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgAudit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OA_Org",
                        column: x => x.OrganizationId,
                        principalTable: "Organization",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "OrgMember",
                columns: table => new
                {
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AppUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Role = table.Column<byte>(type: "TINYINT", nullable: false, defaultValue: (byte)0, comment: "0 Member, 1 OrgAdmin")
                        .Annotation("Relational:DefaultConstraintName", "DF_OM_Role"),
                    InvitedByEmail = table.Column<string>(type: "VARCHAR(320)", nullable: true),
                    JoinedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LeftAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrgMember", x => new { x.OrganizationId, x.AppUserId });
                    table.ForeignKey(
                        name: "FK_OM_Org",
                        column: x => x.OrganizationId,
                        principalTable: "Organization",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_OM_User",
                        column: x => x.AppUserId,
                        principalTable: "AppUser",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "Workspace",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "NVARCHAR(80)", nullable: false),
                    Description = table.Column<string>(type: "NVARCHAR(200)", nullable: true),
                    PlanId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    LimitsOverrides = table.Column<string>(type: "NVARCHAR(MAX)", nullable: true),
                    Status = table.Column<byte>(type: "TINYINT", nullable: false, defaultValue: (byte)0, comment: "0 Active, 1 Archived")
                        .Annotation("Relational:DefaultConstraintName", "DF_WS_Status"),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WS_Org",
                        column: x => x.OrganizationId,
                        principalTable: "Organization",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_WS_Plan",
                        column: x => x.PlanId,
                        principalTable: "Plan",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_Org_Slug",
                table: "Organization",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UQ_Org_Subdomain",
                table: "Organization",
                column: "Subdomain",
                unique: true,
                filter: "[Subdomain] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_OrgAudit_Org_Actor",
                table: "OrgAuditEntry",
                columns: new[] { "OrganizationId", "ActorAppUserId", "AtUtc" },
                descending: new[] { false, false, true });

            migrationBuilder.CreateIndex(
                name: "IX_OrgAudit_Org_At",
                table: "OrgAuditEntry",
                columns: new[] { "OrganizationId", "AtUtc" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "UQ_Workspace_Org_Name",
                table: "Workspace",
                columns: new[] { "OrganizationId", "Name" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_AppUser_PrimaryOrg",
                table: "AppUser",
                column: "PrimaryOrgId",
                principalTable: "Organization",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppUser_PrimaryOrg",
                table: "AppUser");

            migrationBuilder.DropTable(
                name: "OrgAuditEntry");

            migrationBuilder.DropTable(
                name: "OrgMember");

            migrationBuilder.DropTable(
                name: "Workspace");

            migrationBuilder.DropTable(
                name: "Organization");

            migrationBuilder.DropColumn(
                name: "PrimaryOrgId",
                table: "AppUser");
        }
    }
}
