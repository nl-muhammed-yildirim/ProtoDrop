using wa.domain.Privacy;

namespace wa.domain;

/// <summary>An organization (F-ENT-003, FR-040-1). TA-3.2 addition: dbo.Organization. EU region only (D-41).</summary>
public class Organization
{
    /// <summary>Maximum length of <see cref="Name"/> (NVARCHAR width).</summary>
    public const int NameMaxLength = 80;

    /// <summary>Minimum length of <see cref="Slug"/> (FR-040-1).</summary>
    public const int SlugMinLength = 3;

    /// <summary>Maximum length of <see cref="Slug"/> (FR-040-1).</summary>
    public const int SlugMaxLength = 32;

    /// <summary>Maximum length of <see cref="Region"/> (VARCHAR width).</summary>
    public const int RegionMaxLength = 16;

    /// <summary>Maximum length of <see cref="Subdomain"/> (VARCHAR width).</summary>
    public const int SubdomainMaxLength = 64;

    /// <summary>The only region of this release (D-41, FR-041-1 wire value).</summary>
    public const string DefaultRegion = "westeurope";

    /// <summary>Primary key.</summary>
    public Guid Id { get; set; }

    /// <summary>Unique URL slug, 3 to 32 chars of <c>a-z0-9-</c>.</summary>
    public string Slug { get; set; } = null!;

    /// <summary>Display name of the organization; PII (TA-9.4).</summary>
    [Pii]
    public string Name { get; set; } = null!;

    /// <summary>The organization plan (the Business plan, D-07).</summary>
    public Guid PlanId { get; set; }

    /// <summary>Data region wire value (D-41: EU only, shown as text).</summary>
    public string Region { get; set; } = DefaultRegion;

    /// <summary>Custom subdomain; null until F-ENT-005.</summary>
    public string? Subdomain { get; set; }

    /// <summary>UTC instant the organization was created.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
