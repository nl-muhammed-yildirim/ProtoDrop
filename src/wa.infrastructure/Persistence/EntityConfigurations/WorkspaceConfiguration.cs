using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>F-ENT-006 TA-3.2 addition: dbo.Workspace (General only in this release, D-41).</summary>
public sealed class WorkspaceConfiguration : IEntityTypeConfiguration<Workspace>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Workspace> b)
    {
        b.ToTable("Workspace");
        b.HasKey(w => w.Id).HasName("PK_Workspace");

        b.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(w => w.OrganizationId)
            .HasConstraintName("FK_WS_Org")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(w => w.Name).HasColumnType($"NVARCHAR({Workspace.NameMaxLength})").IsRequired();
        b.Property(w => w.Description).HasColumnType($"NVARCHAR({Workspace.DescriptionMaxLength})");

        b.HasOne<Plan>()
            .WithMany()
            .HasForeignKey(w => w.PlanId)
            .HasConstraintName("FK_WS_Plan")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(w => w.LimitsOverrides).HasColumnType("NVARCHAR(MAX)");

        var status = b.Property(w => w.Status);
        status.HasColumnType("TINYINT").HasDefaultValue(Workspace.ActiveStatus).HasComment("0 Active, 1 Archived");
        status.Metadata.SetAnnotation("Relational:DefaultConstraintName", "DF_WS_Status");

        b.Property(w => w.CreatedAtUtc).HasColumnType("datetime2");

        // Also covers the OrganizationId FK (the FK index convention is removed in WaDbContext).
        b.HasIndex(w => new { w.OrganizationId, w.Name }).IsUnique().HasDatabaseName("UQ_Workspace_Org_Name");
    }
}
