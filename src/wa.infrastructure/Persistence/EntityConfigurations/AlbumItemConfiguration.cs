using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (F-ALB-003): dbo.AlbumItem + IX_AlbumItem_Album / IX_AlbumItem_B.</summary>
public sealed class AlbumItemConfiguration : IEntityTypeConfiguration<AlbumItem>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<AlbumItem> b)
    {
        b.ToTable("AlbumItem");
        b.HasKey(i => i.Id).HasName("PK_AlbumItem");

        b.HasOne<Album>()
            .WithMany()
            .HasForeignKey(i => i.AlbumId)
            .HasConstraintName("FK_AlbumItem_Album")
            .OnDelete(DeleteBehavior.NoAction);

        b.HasOne<BlobRef>()
            .WithMany()
            .HasForeignKey(i => i.BlobRefId)
            .HasConstraintName("FK_AlbumItem_B")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(i => i.OriginalName).HasColumnType($"NVARCHAR({AlbumItem.OriginalNameMaxLength})").IsRequired();
        b.Property(i => i.SizeBytes).HasColumnType("BIGINT");
        b.Property(i => i.ContentType).HasColumnType("VARCHAR(200)");
        b.Property(i => i.ContributorName).HasColumnType($"NVARCHAR({AlbumItem.ContributorNameMaxLength})");
        b.Property(i => i.CreatedAtUtc).HasColumnType("datetime2");

        // (AlbumId, SortOrder) — album listing in stored order; also covers the FK.
        b.HasIndex(i => new { i.AlbumId, i.SortOrder }).HasDatabaseName("IX_AlbumItem_Album");
        // The storage meter joins blob refs to album items.
        b.HasIndex(i => i.BlobRefId).HasDatabaseName("IX_AlbumItem_B");
    }
}
