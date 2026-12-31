namespace wa.domain;

/// <summary>Stored values of <see cref="IdpConfig.Provider"/> (F-ENT-001 DDL: 0 Entra OIDC, 1 SAML).</summary>
public static class IdpProvider
{
    /// <summary>Microsoft Entra ID over OpenID Connect (FR-038-1).</summary>
    public const byte EntraOidc = 0;

    /// <summary>SAML 2.0 (FR-038-3, US-038-03; not built yet).</summary>
    public const byte Saml = 1;
}
