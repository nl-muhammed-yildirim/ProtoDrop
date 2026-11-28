using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-025-3): dbo.Collection + UQ_Collection_LinkId / IX_Collection_Owner / IX_Collection_Due (US-025-04).</summary>
public sealed class CollectionConfiguration : IEntityTypeConfiguration<Collection>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Collection> b)
    {
        b.ToTable("Collection");
        b.HasKey(c => c.Id).HasName("PK_Collection");

        // FK_Collection_Owner -> dbo.AppUser(Id); NOT NULL owner, NO ACTION default.
        b.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(c => c.OwnerAppUserId)
            .HasConstraintName("FK_Collection_Owner")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(c => c.Title).HasColumnType($"NVARCHAR({Collection.TitleMaxLength})").IsRequired();
        b.Property(c => c.Description).HasColumnType($"NVARCHAR({Collection.DescriptionMaxLength})");
        b.Property(c => c.DueAtUtc).HasColumnType("datetime2");
        b.Property(c => c.Status).HasColumnType("TINYINT").HasComment("0 Open,1 PastDue,2 Closed");

        // CHAR(8) NOT NULL CONSTRAINT UQ_Collection_LinkId UNIQUE (TA-9.6 link ID).
        b.Property(c => c.LinkId).HasColumnType("CHAR(8)").IsRequired();
        b.HasIndex(c => c.LinkId).IsUnique().HasDatabaseName("UQ_Collection_LinkId");

        b.Property(c => c.CreatedAtUtc).HasColumnType("datetime2");
        b.Property(c => c.ClosedAtUtc).HasColumnType("datetime2");

        // FR-025-1 field setup. No HasDefaultValue: a bool store default makes EF skip false on insert (US-025-03); the handler applies the defaults.
        b.Property(c => c.RequireName).HasColumnType("BIT").IsRequired();
        b.Property(c => c.RequireEmail).HasColumnType("BIT").IsRequired();
        b.Property(c => c.RequireFiles).HasColumnType("BIT").IsRequired();

        // The automatic FK index is suppressed (WaDbContext.ConfigureConventions); this composite covers the FK and serves the owner's list.
        b.HasIndex(c => new { c.OwnerAppUserId, c.CreatedAtUtc }).HasDatabaseName("IX_Collection_Owner");

        // US-025-04: F-COL-004 timer query (TA-3.2 addition).
        b.HasIndex(c => new { c.Status, c.DueAtUtc }).HasDatabaseName("IX_Collection_Due");
    }
}
