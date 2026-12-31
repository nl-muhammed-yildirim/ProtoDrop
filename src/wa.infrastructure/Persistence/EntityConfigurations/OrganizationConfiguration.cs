using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>F-ENT-003 TA-3.2 addition: dbo.Organization. UQ_Org_Subdomain is a filtered unique index (SQL Server lets a plain UNIQUE hold only one NULL).</summary>
public sealed class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Organization> b)
    {
        b.ToTable("Organization");
        b.HasKey(o => o.Id).HasName("PK_Org");

        b.Property(o => o.Slug).HasColumnType($"VARCHAR({Organization.SlugMaxLength})").IsRequired();
        b.HasIndex(o => o.Slug).IsUnique().HasDatabaseName("UQ_Org_Slug");

        b.Property(o => o.Name).HasColumnType($"NVARCHAR({Organization.NameMaxLength})").IsRequired();

        b.HasOne<Plan>()
            .WithMany()
            .HasForeignKey(o => o.PlanId)
            .HasConstraintName("FK_Org_Plan")
            .OnDelete(DeleteBehavior.NoAction);

        var region = b.Property(o => o.Region);
        region.HasColumnType($"VARCHAR({Organization.RegionMaxLength})").HasDefaultValue(Organization.DefaultRegion).IsRequired();
        region.Metadata.SetAnnotation("Relational:DefaultConstraintName", "DF_Org_Region");

        b.Property(o => o.Subdomain).HasColumnType($"VARCHAR({Organization.SubdomainMaxLength})");
        b.HasIndex(o => o.Subdomain).IsUnique().HasDatabaseName("UQ_Org_Subdomain");

        b.Property(o => o.CreatedAtUtc).HasColumnType("datetime2");

        // US-039-03: SCIM secret as SHA-256 hashes (owner decision 2026-12-31, ADR-029).
        b.Property(o => o.ScimSecretHash).HasColumnType("binary(32)");
        b.Property(o => o.ScimPreviousSecretHash).HasColumnType("binary(32)");
        b.Property(o => o.ScimPreviousSecretExpiresAtUtc).HasColumnType("datetime2");
        b.Property(o => o.ScimLastSyncAtUtc).HasColumnType("datetime2");
        b.Property(o => o.ScimLastRejectedAtUtc).HasColumnType("datetime2");
    }
}
