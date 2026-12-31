using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace wa.infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddIdpConfig : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IdpConfig",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OrganizationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<byte>(type: "TINYINT", nullable: false, comment: "0 Entra OIDC, 1 SAML"),
                    ClientId = table.Column<string>(type: "VARCHAR(128)", nullable: true),
                    TenantId = table.Column<string>(type: "VARCHAR(64)", nullable: true),
                    Issuer = table.Column<string>(type: "VARCHAR(500)", nullable: true),
                    MetadataUrl = table.Column<string>(type: "VARCHAR(500)", nullable: true),
                    EntityId = table.Column<string>(type: "VARCHAR(500)", nullable: true),
                    SsoUrl = table.Column<string>(type: "VARCHAR(500)", nullable: true),
                    CertBase64 = table.Column<string>(type: "VARCHAR(MAX)", nullable: true),
                    RequiredGroup = table.Column<string>(type: "VARCHAR(128)", nullable: true),
                    Enforced = table.Column<bool>(type: "bit", nullable: false, defaultValue: false)
                        .Annotation("Relational:DefaultConstraintName", "DF_Idp_Enforced"),
                    LogoutUrl = table.Column<string>(type: "VARCHAR(500)", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdpConfig", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Idp_Org",
                        column: x => x.OrganizationId,
                        principalTable: "Organization",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateIndex(
                name: "UQ_IdpConfig_Org_Provider",
                table: "IdpConfig",
                columns: new[] { "OrganizationId", "Provider" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IdpConfig");
        }
    }
}
