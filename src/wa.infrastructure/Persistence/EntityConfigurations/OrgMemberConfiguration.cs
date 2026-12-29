using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>F-ENT-003 TA-3.2 addition: dbo.OrgMember, key (OrganizationId, AppUserId).</summary>
public sealed class OrgMemberConfiguration : IEntityTypeConfiguration<OrgMember>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<OrgMember> b)
    {
        b.ToTable("OrgMember");
        b.HasKey(m => new { m.OrganizationId, m.AppUserId }).HasName("PK_OrgMember");

        b.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(m => m.OrganizationId)
            .HasConstraintName("FK_OM_Org")
            .OnDelete(DeleteBehavior.NoAction);

        b.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(m => m.AppUserId)
            .HasConstraintName("FK_OM_User")
            .OnDelete(DeleteBehavior.NoAction);

        b.HasOne<Workspace>()
            .WithMany()
            .HasForeignKey(m => m.WorkspaceId)
            .HasConstraintName("FK_OM_WS")
            .OnDelete(DeleteBehavior.NoAction); // US-043-03 (FR-043-2): null = General

        var role = b.Property(m => m.Role);
        role.HasColumnType("TINYINT").HasDefaultValue(OrgMemberRole.Member).HasComment("0 Member, 1 OrgAdmin");
        role.Metadata.SetAnnotation("Relational:DefaultConstraintName", "DF_OM_Role");

        b.Property(m => m.InvitedByEmail).HasColumnType($"VARCHAR({OrgMember.InvitedByEmailMaxLength})");
        b.Property(m => m.JoinedAtUtc).HasColumnType("datetime2");
        b.Property(m => m.LeftAtUtc).HasColumnType("datetime2");
    }
}
