namespace wa.application.UseCases.Sso;

/// <summary>Result of <see cref="ISsoAccountStore.CreateJitAsync"/>.</summary>
/// <param name="Created">True when the account was created; false when the email was already taken, and then nothing is written.</param>
/// <param name="ScimDeactivatedId">The inactive SCIM resource that ended the new membership in the same transaction; null when none did.</param>
public sealed record SsoJitResult(bool Created, Guid? ScimDeactivatedId = null);
