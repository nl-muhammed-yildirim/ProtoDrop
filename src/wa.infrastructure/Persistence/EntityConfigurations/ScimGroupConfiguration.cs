using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>US-039-02 (D-57) TA-3.2 addition: dbo.ScimGroup, unique on (OrganizationId, Name); the database collation makes the name case-insensitive.</summary>
public sealed class ScimGroupConfiguration : IEntityTypeConfiguration<ScimGroup>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ScimGroup> b)
    {
        b.ToTable("ScimGroup");
        b.HasKey(s => s.Id).HasName("PK_ScimGroup");

        b.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(s => s.OrganizationId)
            .HasConstraintName("FK_SG_Org")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(s => s.Name).HasColumnType($"NVARCHAR({ScimGroup.NameMaxLength})").IsRequired();
        b.Property(s => s.ExternalId).HasColumnType($"NVARCHAR({ScimGroup.ExternalIdMaxLength})");
        b.Property(s => s.CreatedAtUtc).HasColumnType("datetime2");
        b.Property(s => s.UpdatedAtUtc).HasColumnType("datetime2");

        b.HasIndex(s => new { s.OrganizationId, s.Name }).IsUnique().HasDatabaseName("UQ_ScimGroup_Org_Name");
    }
}
