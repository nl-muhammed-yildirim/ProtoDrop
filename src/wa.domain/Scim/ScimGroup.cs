using wa.domain.Privacy;

namespace wa.domain.Scim;

/// <summary>US-039-02 (D-56, D-57): a SCIM group resource of one organization. TA-3.2: dbo.ScimGroup, unique on (OrganizationId, Name). A group grants nothing (D-58).</summary>
public class ScimGroup
{
    /// <summary>Maximum length of <see cref="Name"/>.</summary>
    public const int NameMaxLength = 256;

    /// <summary>Maximum length of <see cref="ExternalId"/>.</summary>
    public const int ExternalIdMaxLength = 256;

    /// <summary>Primary key; the SCIM resource id.</summary>
    public Guid Id { get; set; }

    /// <summary>The owning organization; every query is scoped by it.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>SCIM <c>displayName</c>; unique per organization, case-insensitive.</summary>
    [NotPii("group label set by the org's identity provider; not PII under TA-9.4")]
    public string Name { get; set; } = null!;

    /// <summary>SCIM <c>externalId</c> from the IdP, or null.</summary>
    public string? ExternalId { get; set; }

    /// <summary>UTC instant the resource was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>UTC instant the resource last changed.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
