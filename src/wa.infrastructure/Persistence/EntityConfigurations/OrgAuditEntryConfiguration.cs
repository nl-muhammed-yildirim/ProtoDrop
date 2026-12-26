using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>F-ENT-003 TA-3.2 addition (FR-040-5): dbo.OrgAuditEntry + two descending indexes; append-only.</summary>
public sealed class OrgAuditEntryConfiguration : IEntityTypeConfiguration<OrgAuditEntry>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OrgAuditEntry> b)
    {
        b.ToTable("OrgAuditEntry");
        b.HasKey(e => e.Id).HasName("PK_OrgAudit");
        b.Property(e => e.Id).ValueGeneratedOnAdd();

        b.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(e => e.OrganizationId)
            .HasConstraintName("FK_OA_Org")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(e => e.ActorEmail).HasColumnType($"VARCHAR({OrgAuditEntry.ActorEmailMaxLength})");
        b.Property(e => e.Action).HasColumnType($"VARCHAR({OrgAuditEntry.ActionMaxLength})").IsRequired();
        b.Property(e => e.EntityType).HasColumnType($"VARCHAR({OrgAuditEntry.EntityTypeMaxLength})").IsRequired();
        b.Property(e => e.IpHash).HasColumnType($"VARCHAR({OrgAuditEntry.HashMaxLength})");
        b.Property(e => e.AtUtc).HasColumnType("datetime2");
        b.Property(e => e.DetailsJson).HasColumnType("NVARCHAR(MAX)");

        b.HasIndex(e => new { e.OrganizationId, e.AtUtc }).IsDescending(false, true).HasDatabaseName("IX_OrgAudit_Org_At");
        b.HasIndex(e => new { e.OrganizationId, e.ActorAppUserId, e.AtUtc }).IsDescending(false, false, true).HasDatabaseName("IX_OrgAudit_Org_Actor");

        // Append-only: a saved row can never be modified through EF.
        foreach (var property in b.Metadata.GetProperties())
            property.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
    }
}
