using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;
using wa.domain.Scim;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>US-039-01 (D-49) TA-3.2 addition: dbo.ScimUser, unique on (OrganizationId, UserName).</summary>
public sealed class ScimUserConfiguration : IEntityTypeConfiguration<ScimUser>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<ScimUser> b)
    {
        b.ToTable("ScimUser");
        b.HasKey(s => s.Id).HasName("PK_ScimUser");

        b.HasOne<Organization>()
            .WithMany()
            .HasForeignKey(s => s.OrganizationId)
            .HasConstraintName("FK_SU_Org")
            .OnDelete(DeleteBehavior.NoAction);

        b.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(s => s.AppUserId)
            .HasConstraintName("FK_SU_User")
            .OnDelete(DeleteBehavior.NoAction);

        b.Property(s => s.UserName).HasColumnType($"VARCHAR({ScimUser.UserNameMaxLength})").IsRequired();
        b.Property(s => s.ExternalId).HasColumnType($"NVARCHAR({ScimUser.ExternalIdMaxLength})");
        b.Property(s => s.DisplayName).HasColumnType($"NVARCHAR({ScimUser.DisplayNameMaxLength})");
        b.Property(s => s.GivenName).HasColumnType($"NVARCHAR({ScimUser.NamePartMaxLength})");
        b.Property(s => s.FamilyName).HasColumnType($"NVARCHAR({ScimUser.NamePartMaxLength})");
        b.Property(s => s.WorkEmail).HasColumnType($"VARCHAR({ScimUser.UserNameMaxLength})");
        b.Property(s => s.Ownership).HasColumnType("TINYINT").HasComment("1 created, 2 pending, 3 linked");
        b.Property(s => s.CreatedAtUtc).HasColumnType("datetime2");
        b.Property(s => s.UpdatedAtUtc).HasColumnType("datetime2");

        b.HasIndex(s => new { s.OrganizationId, s.UserName }).IsUnique().HasDatabaseName("UQ_ScimUser_Org_UserName");
        b.HasIndex(s => new { s.OrganizationId, s.ExternalId }).HasDatabaseName("IX_ScimUser_Org_Ext");
        b.HasIndex(s => s.AppUserId).HasDatabaseName("IX_ScimUser_User");
    }
}
