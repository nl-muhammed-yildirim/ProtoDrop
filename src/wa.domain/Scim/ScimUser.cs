using wa.domain.Privacy;

namespace wa.domain.Scim;

/// <summary>US-039-01 (D-49): a SCIM user resource of one organization. TA-3.2: dbo.ScimUser, unique on (OrganizationId, UserName).</summary>
public class ScimUser
{
    /// <summary>Maximum length of <see cref="UserName"/> and <see cref="WorkEmail"/>.</summary>
    public const int UserNameMaxLength = 320;

    /// <summary>Maximum length of <see cref="ExternalId"/>.</summary>
    public const int ExternalIdMaxLength = 256;

    /// <summary>Maximum length of <see cref="DisplayName"/>.</summary>
    public const int DisplayNameMaxLength = 256;

    /// <summary>Maximum length of <see cref="GivenName"/> and <see cref="FamilyName"/>.</summary>
    public const int NamePartMaxLength = 128;

    /// <summary>Primary key; the SCIM resource id.</summary>
    public Guid Id { get; set; }

    /// <summary>The owning organization; every query is scoped by it.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>SCIM <c>userName</c>, stored as sent; PII (TA-9.4).</summary>
    [Pii]
    public string UserName { get; set; } = null!;

    /// <summary>SCIM <c>externalId</c> from the IdP; PII (TA-9.4).</summary>
    [Pii]
    public string? ExternalId { get; set; }

    /// <summary>SCIM <c>displayName</c>; PII (TA-9.4).</summary>
    [Pii]
    public string? DisplayName { get; set; }

    /// <summary>SCIM <c>name.givenName</c>; PII (TA-9.4).</summary>
    [Pii]
    public string? GivenName { get; set; }

    /// <summary>SCIM <c>name.familyName</c>; PII (TA-9.4).</summary>
    [Pii]
    public string? FamilyName { get; set; }

    /// <summary>SCIM work email; PII (TA-9.4).</summary>
    [Pii]
    public string? WorkEmail { get; set; }

    /// <summary>SCIM <c>active</c>.</summary>
    public bool Active { get; set; }

    /// <summary>The ProtoDrop account this resource points at; null while <see cref="Ownership"/> is pending.</summary>
    public Guid? AppUserId { get; set; }

    /// <summary>See <see cref="ScimOwnership"/>.</summary>
    public byte Ownership { get; set; }

    /// <summary>UTC instant the resource was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>UTC instant the resource last changed.</summary>
    public DateTime UpdatedAtUtc { get; set; }
}
