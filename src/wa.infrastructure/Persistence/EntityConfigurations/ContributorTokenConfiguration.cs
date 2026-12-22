using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (F-ALB-003): dbo.ContributorToken + IX_ContributorToken_Album.</summary>
public sealed class ContributorTokenConfiguration : IEntityTypeConfiguration<ContributorToken>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ContributorToken> b)
    {
        b.ToTable("ContributorToken");
        b.HasKey(t => t.Id).HasName("PK_ContributorToken");

        b.HasOne<Album>()
            .WithMany()
            .HasForeignKey(t => t.AlbumId)
            .HasConstraintName("FK_ContributorToken_Album")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(t => t.Name).HasColumnType($"NVARCHAR({ContributorToken.NameMaxLength})");
        b.Property(t => t.ExpiresAtUtc).HasColumnType("datetime2");
        b.Property(t => t.RevokedAtUtc).HasColumnType("datetime2");

        b.HasIndex(t => t.AlbumId).HasDatabaseName("IX_ContributorToken_Album");
    }
}
