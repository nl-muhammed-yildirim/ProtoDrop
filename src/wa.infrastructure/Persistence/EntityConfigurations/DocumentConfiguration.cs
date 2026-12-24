using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-030-2): dbo.Document + UQ_Document_LinkId / IX_Document_Owner.</summary>
public sealed class DocumentConfiguration : IEntityTypeConfiguration<Document>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Document> b)
    {
        b.ToTable("Document");
        b.HasKey(d => d.Id).HasName("PK_Document");

        // FK_Document_Owner -> dbo.AppUser(Id); NOT NULL owner, NO ACTION.
        b.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(d => d.OwnerAppUserId)
            .HasConstraintName("FK_Document_Owner")
            .OnDelete(DeleteBehavior.NoAction);

        // FK_Document_Source -> dbo.BlobRef(Id); NOT NULL source file, NO ACTION.
        b.HasOne<BlobRef>()
            .WithMany()
            .HasForeignKey(d => d.SourceBlobRefId)
            .HasConstraintName("FK_Document_Source")
            .OnDelete(DeleteBehavior.NoAction);

        // FK_Document_Pdf -> dbo.BlobRef(Id); nullable converted PDF, NO ACTION.
        b.HasOne<BlobRef>()
            .WithMany()
            .HasForeignKey(d => d.PdfBlobRefId)
            .HasConstraintName("FK_Document_Pdf")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(d => d.Title).HasColumnType($"NVARCHAR({Document.TitleMaxLength})").IsRequired();
        b.Property(d => d.Status).HasColumnType("TINYINT").HasComment("0 Draft, 1 Sending, 2 Signed, 3 Completed, 4 Voided");

        // CHAR(8) NOT NULL CONSTRAINT UQ_Document_LinkId UNIQUE (TA-9.6 link ID).
        b.Property(d => d.LinkId).HasColumnType("CHAR(8)").IsRequired();
        b.HasIndex(d => d.LinkId).IsUnique().HasDatabaseName("UQ_Document_LinkId");

        b.Property(d => d.CreatedAtUtc).HasColumnType("datetime2");

        // The automatic FK index is suppressed (WaDbContext.ConfigureConventions); this composite covers the owner FK.
        b.HasIndex(d => new { d.OwnerAppUserId, d.CreatedAtUtc }).HasDatabaseName("IX_Document_Owner");
    }
}
