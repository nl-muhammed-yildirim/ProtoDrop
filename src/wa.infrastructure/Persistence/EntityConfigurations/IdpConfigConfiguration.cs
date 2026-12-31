using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>F-ENT-001 TA-3.2 addition: dbo.IdpConfig (spec DDL only; the unique constraint is the only index).</summary>
public sealed class IdpConfigConfiguration : IEntityTypeConfiguration<IdpConfig>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<IdpConfig> b)
    {
        b.ToTable("IdpConfig");
        b.HasKey(i => i.Id).HasName("PK_IdpConfig");

        b.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(i => i.OrganizationId)
            .HasConstraintName("FK_Idp_Org")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(i => i.Provider).HasColumnType("TINYINT").HasComment("0 Entra OIDC, 1 SAML");
        b.Property(i => i.ClientId).HasColumnType($"VARCHAR({IdpConfig.ClientIdMaxLength})");
        b.Property(i => i.TenantId).HasColumnType($"VARCHAR({IdpConfig.TenantIdMaxLength})");
        b.Property(i => i.Issuer).HasColumnType($"VARCHAR({IdpConfig.UrlMaxLength})");
        b.Property(i => i.MetadataUrl).HasColumnType($"VARCHAR({IdpConfig.UrlMaxLength})");
        b.Property(i => i.EntityId).HasColumnType($"VARCHAR({IdpConfig.UrlMaxLength})");
        b.Property(i => i.SsoUrl).HasColumnType($"VARCHAR({IdpConfig.UrlMaxLength})");
        b.Property(i => i.CertBase64).HasColumnType("VARCHAR(MAX)");
        b.Property(i => i.RequiredGroup).HasColumnType($"VARCHAR({IdpConfig.RequiredGroupMaxLength})");

        // BIT NOT NULL CONSTRAINT DF_Idp_Enforced DEFAULT 0
        var enforced = b.Property(i => i.Enforced);
        enforced.HasDefaultValue(false);
        enforced.Metadata.SetAnnotation("Relational:DefaultConstraintName", "DF_Idp_Enforced");

        b.Property(i => i.LogoutUrl).HasColumnType($"VARCHAR({IdpConfig.UrlMaxLength})");
        b.Property(i => i.CreatedAtUtc).HasColumnType("datetime2");

        // Also covers the OrganizationId FK (the FK index convention is removed in WaDbContext).
        b.HasIndex(i => new { i.OrganizationId, i.Provider }).IsUnique().HasDatabaseName("UQ_IdpConfig_Org_Provider");
    }
}
