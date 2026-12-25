using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2 addition (FR-031-3): dbo.Signature; one row per signer (UQ_Signature_Recipient is the AC-031-4 backstop).</summary>
public sealed class SignatureConfiguration : IEntityTypeConfiguration<Signature>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Signature> b)
    {
        b.ToTable("Signature");
        b.HasKey(s => s.Id).HasName("PK_Signature");

        // FK_Sig_Recip -> dbo.DocumentRecipient(Id); the signature goes with its signer (and so with the document).
        b.HasOne<DocumentRecipient>()
            .WithMany()
            .HasForeignKey(s => s.DocumentRecipientId)
            .HasConstraintName("FK_Sig_Recip")
            .OnDelete(DeleteBehavior.Cascade);

        // FK_Sig_Blob -> dbo.BlobRef(Id); NO ACTION like Document.SourceBlobRefId, so there is no second cascade path.
        b.HasOne<BlobRef>()
            .WithMany()
            .HasForeignKey(s => s.SigBlobRefId)
            .HasConstraintName("FK_Sig_Blob")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(s => s.Method).HasColumnType("TINYINT").HasComment("0 Draw, 1 Type, 2 Upload");
        b.Property(s => s.PageNumber).HasColumnType("INT").HasDefaultValue(1);
        b.Property(s => s.SignedAtUtc).HasColumnType("datetime2");

        b.HasIndex(s => s.DocumentRecipientId).IsUnique().HasDatabaseName("UQ_Signature_Recipient");
    }
}
