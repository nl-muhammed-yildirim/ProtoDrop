namespace wa.application.UseCases.Sso;

/// <summary>URL builders of the SSO routes (US-038-01).</summary>
public static class SsoUrls
{
    /// <summary>The OIDC redirect URI of an organization: <c>{apiBase}/api/v1/auth/sso/oidc/{slug}/callback</c> (FR-038-1).</summary>
    /// <param name="apiBase"><c>Wa:Url:Api</c>.</param>
    /// <param name="slug">Organization slug.</param>
    /// <returns>The absolute redirect URI.</returns>
    public static string CallbackUri(string apiBase, string slug) =>
        $"{apiBase.TrimEnd('/')}/api/v1/auth/sso/oidc/{slug}/callback";

    /// <summary>The SPA sign-in page the member callback redirects to: <c>{publicBase}/account?org={slug}&amp;sso={wire}</c> (D2).</summary>
    /// <param name="publicBase"><c>Wa:Url:Public</c>.</param>
    /// <param name="slug">Organization slug, echoed as typed.</param>
    /// <param name="outcome">The outcome to show.</param>
    /// <returns>The absolute URL.</returns>
    public static string SignInUri(string publicBase, string slug, SsoMemberOutcome outcome) =>
        $"{publicBase.TrimEnd('/')}/account?org={Uri.EscapeDataString(slug)}&sso={SsoMemberOutcomeWire.ToWire(outcome)}";

    /// <summary>The SPA result page the callback redirects to: <c>{publicBase}/org/sso-test?outcome=…</c>.</summary>
    /// <param name="publicBase"><c>Wa:Url:Public</c>.</param>
    /// <param name="outcome">The outcome to show.</param>
    /// <returns>The absolute URL.</returns>
    public static string ResultUri(string publicBase, SsoTestOutcome outcome) =>
        $"{publicBase.TrimEnd('/')}/org/sso-test?outcome={SsoTestOutcomeWire.ToWire(outcome)}";
}
