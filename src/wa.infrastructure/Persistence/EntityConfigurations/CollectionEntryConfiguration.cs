using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-026-6): dbo.CollectionEntry + IX_CollectionEntry_Collection.</summary>
public sealed class CollectionEntryConfiguration : IEntityTypeConfiguration<CollectionEntry>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<CollectionEntry> b)
    {
        b.ToTable("CollectionEntry");
        b.HasKey(e => e.Id).HasName("PK_CollectionEntry");

        // FK_CollectionEntry_Collection -> dbo.Collection(Id); NO ACTION.
        b.HasOne<Collection>()
            .WithMany()
            .HasForeignKey(e => e.CollectionId)
            .HasConstraintName("FK_CollectionEntry_Collection")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(e => e.SenderName).HasColumnType($"NVARCHAR({CollectionEntry.SenderNameMaxLength})");
        b.Property(e => e.SenderEmail).HasColumnType($"VARCHAR({CollectionEntry.SenderEmailMaxLength})");
        b.Property(e => e.SizeBytes).HasColumnType("BIGINT");
        b.Property(e => e.FileCount).HasColumnType("INT");
        b.Property(e => e.Status).HasColumnType("TINYINT").HasComment("0 Received,1 Accepted,2 Declined,3 Done");
        b.Property(e => e.CreatedAtUtc).HasColumnType("datetime2");
        b.Property(e => e.DoneAtUtc).HasColumnType("datetime2");

        // The automatic FK index is suppressed (WaDbContext.ConfigureConventions); this composite covers the FK and serves the owner's entry list.
        b.HasIndex(e => new { e.CollectionId, e.CreatedAtUtc }).HasDatabaseName("IX_CollectionEntry_Collection");
    }
}
