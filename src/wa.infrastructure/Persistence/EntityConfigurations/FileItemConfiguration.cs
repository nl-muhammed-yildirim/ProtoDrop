using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2: dbo.FileItem + IX_FileItem_T; US-026-01 adds the optional collection-entry parent (FK_FileItem_CE, IX_FileItem_CE, CK_FileItem_Parent).</summary>
public sealed class FileItemConfiguration : IEntityTypeConfiguration<FileItem>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<FileItem> b)
    {
        // CK_FileItem_Parent (FR-026-6): a file belongs to exactly one of a transfer or a collection entry.
        b.ToTable("FileItem", t => t.HasCheckConstraint(
            "CK_FileItem_Parent",
            "([TransferId] IS NOT NULL AND [CollectionEntryId] IS NULL) OR ([TransferId] IS NULL AND [CollectionEntryId] IS NOT NULL)"));
        b.HasKey(f => f.Id).HasName("PK_FileItem");

        // FK_FileItem_T -> dbo.Transfer(Id), FK_FileItem_B -> dbo.BlobRef(Id); DDL has no ON DELETE clause = SQL Server default NO ACTION (EC-052-1).
        b.HasOne<Transfer>()
            .WithMany()
            .HasForeignKey(f => f.TransferId)
            .HasConstraintName("FK_FileItem_T")
            .OnDelete(DeleteBehavior.NoAction);

        // FK_FileItem_CE -> dbo.CollectionEntry(Id) (FR-026-6); optional, NO ACTION.
        b.HasOne<CollectionEntry>()
            .WithMany()
            .HasForeignKey(f => f.CollectionEntryId)
            .HasConstraintName("FK_FileItem_CE")
            .OnDelete(DeleteBehavior.NoAction);

        b.HasOne<BlobRef>()
            .WithMany()
            .HasForeignKey(f => f.BlobRefId)
            .HasConstraintName("FK_FileItem_B")
            .OnDelete(DeleteBehavior.NoAction);

        // TA-3.2 defines no index on BlobRefId — the automatic FK index is suppressed via
        // ForeignKeyIndexConvention removal in WaDbContext.ConfigureConventions (no per-entity API exists).

        // A transfer may hold the same blob in several slots only via distinct rows: (TransferId, BlobRefId) unique.
        b.HasIndex(f => new { f.TransferId, f.BlobRefId }).IsUnique().HasFilter("[TransferId] IS NOT NULL").HasDatabaseName("UQ_FileItem_T_B");

        b.Property(f => f.OriginalName).HasColumnType("NVARCHAR(500)").IsRequired();
        b.Property(f => f.ContentType).HasColumnType("VARCHAR(200)");

        // (TransferId, SortOrder) — file listing in stored order.
        b.HasIndex(f => new { f.TransferId, f.SortOrder }).HasDatabaseName("IX_FileItem_T");

        // (CollectionEntryId, SortOrder) — entry file listing in stored order; also covers the FK.
        b.HasIndex(f => new { f.CollectionEntryId, f.SortOrder }).HasDatabaseName("IX_FileItem_CE");
    }
}
