namespace wa.application.UseCases.Sso;

/// <summary>Result of <see cref="ISsoAccountStore.LinkAsync"/>.</summary>
/// <param name="Outcome">What happened.</param>
/// <param name="ScimDeactivatedId">The inactive SCIM resource that ended the membership in the same transaction; null when none did.</param>
public sealed record SsoLinkResult(SsoLinkOutcome Outcome, Guid? ScimDeactivatedId = null);
