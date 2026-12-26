using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2: dbo.AuthToken (magic links, single-use).</summary>
public sealed class AuthTokenConfiguration : IEntityTypeConfiguration<AuthToken>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<AuthToken> b)
    {
        b.ToTable("AuthToken");
        b.HasKey(t => t.Id).HasName("PK_AuthToken");

        b.Property(t => t.Email).HasColumnType("VARCHAR(320)").IsRequired();
        // CHAR(64) NOT NULL CONSTRAINT UQ_AuthToken_Hash UNIQUE — sha256(token), hex (64 chars).
        b.Property(t => t.TokenHash).HasColumnType("CHAR(64)").IsRequired();
        b.HasIndex(t => t.TokenHash).IsUnique().HasDatabaseName("UQ_AuthToken_Hash");

        // TINYINT NOT NULL — 0=signup, 1=login, 2=forgot, 4=org invite (byte maps to tinyint by convention; explicit per DDL).
        b.Property(t => t.Purpose).HasColumnType("TINYINT");

        // US-040-02 (ADR-023): an org invite is a Purpose 4 token that names its organization; NULL for every other purpose.
        b.HasOne<Organization>().WithMany().HasForeignKey(t => t.OrganizationId).OnDelete(DeleteBehavior.NoAction).HasConstraintName("FK_AuthToken_Org");
        b.HasIndex(t => new { t.OrganizationId, t.Email }).HasDatabaseName("IX_AuthToken_Org_Email");
    }
}
