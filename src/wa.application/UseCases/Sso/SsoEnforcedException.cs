namespace wa.application.UseCases.Sso;

/// <summary>A local credential was proven for an account whose organization requires SSO (FR-038-5); the endpoint maps it to SSO_ENFORCED (403).</summary>
public sealed class SsoEnforcedException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="SsoEnforcedException"/> class.</summary>
    /// <param name="orgSlug">Slug of the enforcing organization.</param>
    public SsoEnforcedException(string orgSlug)
        : base("Sign in with your organization account.")
    {
        OrgSlug = orgSlug;
    }

    /// <summary>Gets the slug of the enforcing organization.</summary>
    public string OrgSlug { get; }
}
