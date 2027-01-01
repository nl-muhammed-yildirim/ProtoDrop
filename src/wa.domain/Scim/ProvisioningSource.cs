namespace wa.domain.Scim;

/// <summary>Closed set of <see cref="AppUser.ProvisioningSource"/> values (F-ENT-002); null means a local account. Byte constants so they compare with the raw column.</summary>
public static class ProvisioningSource
{
    /// <summary>The account was created by an SSO just-in-time sign-in (stored as 1).</summary>
    public const byte SsoJit = 1;

    /// <summary>The account was created by an organization's SCIM provisioning and is still under its control (stored as 2).</summary>
    public const byte Scim = 2;
}
