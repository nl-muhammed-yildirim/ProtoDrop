using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using wa.domain;

namespace wa.infrastructure.Persistence.EntityConfigurations;

/// <summary>TA-3.2: dbo.Plan.</summary>
public sealed class PlanConfiguration : IEntityTypeConfiguration<Plan>
{
    /// <inheritdoc />
    public void Configure(EntityTypeBuilder<Plan> b)
    {
        b.ToTable("Plan");
        b.HasKey(p => p.Id).HasName("PK_Plan");

        b.Property(p => p.Code).HasColumnType("VARCHAR(32)").IsRequired();
        b.HasIndex(p => p.Code).IsUnique().HasDatabaseName("UQ_Plan_Code");

        b.Property(p => p.Name).HasColumnType("VARCHAR(64)").IsRequired();
        b.Property(p => p.LimitsJson).HasColumnType("NVARCHAR(MAX)");
        b.Property(p => p.FeaturesJson).HasColumnType("NVARCHAR(MAX)");
        b.Property(p => p.PriceJson).HasColumnType("NVARCHAR(MAX)");
        var sortOrder = b.Property(p => p.SortOrder);
        sortOrder.HasDefaultValue(0);
        sortOrder.Metadata.SetAnnotation("Relational:DefaultConstraintName", "DF_Plan_Sort");

        // T-052-04 seeds (FR-052-4): fixed GUIDs keep FK values stable across environments (TA-14.3).
        b.HasData(
            new Plan
            {
                Id = Guid.Parse("11111111-0000-4000-8000-000000000001"),
                Code = "free",
                Name = "Free",
                SortOrder = 1,
                LimitsJson = "{\"maxTransferSize\":5368709120,\"maxSingleFile\":5368709120,\"maxZipSize\":4294967296,\"retentionDays\":7,\"graceDays\":3,\"maxDownloads\":100,\"maxEmails\":20,\"storageQuota\":5368709120,\"activeTransfersMax\":20,\"maxLogoSize\":1048576}",
                FeaturesJson = "{\"ads\":true,\"scheduling\":false,\"analytics\":false,\"branding\":false,\"sso_scim\":false,\"collect\":false,\"albums\":false,\"sign\":false}",
                // Free is never checked out.
                PriceJson = "{\"currency\":\"USD\",\"monthly\":{\"amount\":0,\"stripePriceId\":null},\"annual\":{\"amount\":0,\"stripePriceId\":null},\"perSeatMonthly\":null}"
            },
            new Plan
            {
                Id = Guid.Parse("11111111-0000-4000-8000-000000000002"),
                Code = "pro",
                Name = "Pro",
                SortOrder = 2,
                // D-07 confirmed 2026-11-26: Pro 20 GB (maxTransferSize / maxSingleFile).
                LimitsJson = "{\"maxTransferSize\":21474836480,\"maxSingleFile\":21474836480,\"maxZipSize\":9223372036854775807,\"retentionDays\":30,\"graceDays\":3,\"maxDownloads\":1000,\"maxEmails\":100,\"storageQuota\":107374182400,\"activeTransfersMax\":200,\"maxLogoSize\":1048576}",
                FeaturesJson = "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":false,\"collect\":true,\"albums\":true,\"sign\":true}",
                // D-07 placeholder — prices pending D-07; stripePriceId operator-set per runbook (D-12).
                PriceJson = "{\"currency\":\"USD\",\"monthly\":{\"amount\":900,\"stripePriceId\":null},\"annual\":{\"amount\":9000,\"stripePriceId\":null},\"perSeatMonthly\":null}"
            },
            new Plan
            {
                Id = Guid.Parse("11111111-0000-4000-8000-000000000003"),
                Code = "business",
                Name = "Business",
                SortOrder = 3,
                LimitsJson = "{\"maxTransferSize\":107374182400,\"maxSingleFile\":107374182400,\"maxZipSize\":9223372036854775807,\"retentionDays\":90,\"graceDays\":3,\"maxDownloads\":-1,\"maxEmails\":500,\"storageQuota\":1099511627776,\"activeTransfersMax\":-1,\"maxLogoSize\":1048576}",
                FeaturesJson = "{\"ads\":false,\"scheduling\":true,\"analytics\":true,\"branding\":true,\"sso_scim\":true,\"collect\":true,\"albums\":true,\"sign\":true}",
                // D-07 placeholder — prices pending D-07; stripePriceId operator-set per runbook (D-12).
                PriceJson = "{\"currency\":\"USD\",\"monthly\":{\"amount\":1900,\"stripePriceId\":null},\"annual\":{\"amount\":19000,\"stripePriceId\":null},\"perSeatMonthly\":1900}"
            });
    }
}
