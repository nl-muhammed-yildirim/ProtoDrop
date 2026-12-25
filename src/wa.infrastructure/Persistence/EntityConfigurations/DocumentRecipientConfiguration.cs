using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-030-2): dbo.DocumentRecipient + UQ_DocumentRecipient_Order and the order check.</summary>
public sealed class DocumentRecipientConfiguration : IEntityTypeConfiguration<DocumentRecipient>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<DocumentRecipient> b)
    {
        b.ToTable("DocumentRecipient", t => t.HasCheckConstraint("CK_DocumentRecipient_Order", "[Order] >= 1"));
        b.HasKey(r => r.Id).HasName("PK_DocumentRecipient");

        // FK_DocumentRecipient_Document -> dbo.Document(Id); signers go with their document.
        b.HasOne<Document>()
            .WithMany()
            .HasForeignKey(r => r.DocumentId)
            .HasConstraintName("FK_DocumentRecipient_Document")
            .OnDelete(DeleteBehavior.Cascade);

        b.Property(r => r.Address).HasColumnType($"NVARCHAR({CollectionEntry.SenderEmailMaxLength})").IsRequired();
        b.Property(r => r.Status).HasColumnType("TINYINT").HasComment("0 Pending, 1 Signed, 2 Declined");
        b.Property(r => r.SignedAtUtc).HasColumnType("datetime2");
        b.Property(r => r.DeclineReason).HasColumnType($"NVARCHAR({DocumentRecipient.DeclineReasonMaxLength})").IsRequired(false);

        // One signer per position of a document; also covers the DocumentId FK.
        b.HasIndex(r => new { r.DocumentId, r.Order }).IsUnique().HasDatabaseName("UQ_DocumentRecipient_Order");
    }
}
