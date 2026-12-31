namespace wa.domain;

/// <summary>
/// The single-sign-on configuration of one organization and one provider (F-ENT-001 DDL). TA-3.2 addition: dbo.IdpConfig. At most one row per (organization, provider).
/// No column is personal data under TA-9.4: tenant and client ids are directory identifiers. No client secret is stored (D-43: public client + PKCE).
/// </summary>
public class IdpConfig
{
    /// <summary>Maximum length of <see cref="ClientId"/> (VARCHAR width).</summary>
    public const int ClientIdMaxLength = 128;

    /// <summary>Maximum length of <see cref="TenantId"/> (VARCHAR width).</summary>
    public const int TenantIdMaxLength = 64;

    /// <summary>Maximum length of the URL columns <see cref="Issuer"/>, <see cref="MetadataUrl"/>, <see cref="EntityId"/>, <see cref="SsoUrl"/> and <see cref="LogoutUrl"/>.</summary>
    public const int UrlMaxLength = 500;

    /// <summary>Maximum length of <see cref="RequiredGroup"/> (VARCHAR width).</summary>
    public const int RequiredGroupMaxLength = 128;

    /// <summary>Primary key.</summary>
    public Guid Id { get; set; }

    /// <summary>The owning organization.</summary>
    public Guid OrganizationId { get; set; }

    /// <summary>Provider code, see <see cref="IdpProvider"/>.</summary>
    public byte Provider { get; set; }

    /// <summary>Entra application (client) id, a lowercase GUID; null for SAML.</summary>
    public string? ClientId { get; set; }

    /// <summary>Entra directory (tenant) id: a lowercase GUID or a DNS name; null for SAML.</summary>
    public string? TenantId { get; set; }

    /// <summary>Token issuer; stays null for Entra rows (read from discovery at sign-in time).</summary>
    public string? Issuer { get; set; }

    /// <summary>SAML metadata URL (US-038-03).</summary>
    public string? MetadataUrl { get; set; }

    /// <summary>SAML entity id (US-038-03).</summary>
    public string? EntityId { get; set; }

    /// <summary>SAML single sign-on URL (US-038-03).</summary>
    public string? SsoUrl { get; set; }

    /// <summary>SAML signing certificate, Base64 (US-038-03).</summary>
    public string? CertBase64 { get; set; }

    /// <summary>Group the member must belong to (FR-038-4); not used yet.</summary>
    public string? RequiredGroup { get; set; }

    /// <summary>True when members cannot use a local password (FR-038-5); set by a later story, false on insert.</summary>
    public bool Enforced { get; set; }

    /// <summary>Optional IdP logout URL (FR-038-6).</summary>
    public string? LogoutUrl { get; set; }

    /// <summary>UTC time of the first connect; kept on update.</summary>
    public DateTime CreatedAtUtc { get; set; }
}
