using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>US-039-02 (D-56) TA-3.2 addition: dbo.ScimGroupMember; rows follow the group and the SCIM user by cascade.</summary>
public sealed class ScimGroupMemberConfiguration : IEntityTypeConfiguration<ScimGroupMember>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ScimGroupMember> b)
    {
        b.ToTable("ScimGroupMember");
        b.HasKey(m => new { m.ScimGroupId, m.ScimUserId }).HasName("PK_ScimGroupMember");

        b.HasOne<ScimGroup>()
            .WithMany()
            .HasForeignKey(m => m.ScimGroupId)
            .HasConstraintName("FK_SGM_SG")
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne<ScimUser>()
            .WithMany()
            .HasForeignKey(m => m.ScimUserId)
            .HasConstraintName("FK_SGM_ScimUser")
            .OnDelete(DeleteBehavior.Cascade);

        b.HasIndex(m => m.ScimUserId).HasDatabaseName("IX_ScimGroupMember_ScimUserId");
    }
}
