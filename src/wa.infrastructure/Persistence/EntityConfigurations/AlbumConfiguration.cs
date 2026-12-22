using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-034): dbo.Album + UQ_Album_LinkId / IX_Album_Owner.</summary>
public sealed class AlbumConfiguration : IEntityTypeConfiguration<Album>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Album> b)
    {
        b.ToTable("Album");
        b.HasKey(a => a.Id).HasName("PK_Album");

        // FK_Album_Owner -> dbo.AppUser(Id); NOT NULL owner, NO ACTION.
        b.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(a => a.OwnerAppUserId)
            .HasConstraintName("FK_Album_Owner")
            .OnDelete(DeleteBehavior.NoAction);

        // FK_Album_Cover -> dbo.BlobRef(Id); nullable cover, NO ACTION.
        b.HasOne<BlobRef>()
            .WithMany()
            .HasForeignKey(a => a.CoverBlobRefId)
            .HasConstraintName("FK_Album_Cover")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(a => a.Title).HasColumnType($"NVARCHAR({Album.TitleMaxLength})").IsRequired();
        b.Property(a => a.PasswordHash).HasColumnType("VARCHAR(256)");
        b.Property(a => a.MaxSizeBytes).HasColumnType("BIGINT");
        b.Property(a => a.Status).HasColumnType("TINYINT").HasComment("0 Active, 1 Closed");

        // CHAR(8) NOT NULL CONSTRAINT UQ_Album_LinkId UNIQUE (TA-9.6 link ID).
        b.Property(a => a.LinkId).HasColumnType("CHAR(8)").IsRequired();
        b.HasIndex(a => a.LinkId).IsUnique().HasDatabaseName("UQ_Album_LinkId");

        b.Property(a => a.CreatedAtUtc).HasColumnType("datetime2");

        // The automatic FK index is suppressed (WaDbContext.ConfigureConventions); this composite covers the owner FK and serves the My Albums keyset read.
        b.HasIndex(a => new { a.OwnerAppUserId, a.CreatedAtUtc }).HasDatabaseName("IX_Album_Owner");
    }
}
