namespace wa.application.UseCases.Organizations;

/// <summary>What a SCIM secret write did (US-039-03); the wire value goes into the audit details as <c>change</c>.</summary>
public enum ScimSecretChange
{
    /// <summary>The first secret was created; provisioning is on.</summary>
    Generated,

    /// <summary>A new secret replaced the current one; the old one lives on for the grace period.</summary>
    Rotated,

    /// <summary>The current and previous secret were removed; provisioning is off.</summary>
    Revoked,

    /// <summary>Only the previous secret was removed.</summary>
    PreviousRevoked,
}
