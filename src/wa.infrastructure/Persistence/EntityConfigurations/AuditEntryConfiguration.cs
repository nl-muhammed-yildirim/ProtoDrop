using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-032-1): dbo.AuditEntry + IX_Audit_Doc; append-only (US-032-02).</summary>
public sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<AuditEntry> b)
    {
        b.ToTable("AuditEntry");
        b.HasKey(e => e.Id).HasName("PK_AuditEntry");
        b.Property(e => e.Id).ValueGeneratedOnAdd();

        // FK_Audit_Doc -> dbo.Document(Id); no ON DELETE in the spec DDL.
        b.HasOne<Document>()
            .WithMany()
            .HasForeignKey(e => e.DocumentId)
            .HasConstraintName("FK_Audit_Doc")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(e => e.Type).HasColumnType("TINYINT").HasComment("0 Viewed, 1 Signed, 2 Declined, 3 Voided");
        b.Property(e => e.ActorEmail).HasColumnType($"VARCHAR({AuditEntry.ActorEmailMaxLength})");
        b.Property(e => e.IpHash).HasColumnType($"VARCHAR({AuditEntry.HashMaxLength})");
        b.Property(e => e.UserAgentFamily).HasColumnType($"VARCHAR({AuditEntry.HashMaxLength})");
        b.Property(e => e.AtUtc).HasColumnType("datetime2");
        b.Property(e => e.MetaJson).HasColumnType("NVARCHAR(MAX)");

        // Also covers the DocumentId FK (the FK index convention is removed in WaDbContext).
        b.HasIndex(e => new { e.DocumentId, e.AtUtc }).HasDatabaseName("IX_Audit_Doc");

        // US-032-02: append-only. A saved row can never be modified through EF (deletes stay possible for D-40 retention / EC-032-4 erasure).
        foreach (var property in b.Metadata.GetProperties())
            property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
