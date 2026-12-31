namespace wa.application.UseCases.Organizations;

/// <summary>The answer of <see cref="RotateScimSecretCommand"/>: the new secret, shown once, and the card state.</summary>
/// <param name="Secret">The plain secret; the only time it exists outside the IdP.</param>
/// <param name="Status">The card state after the change.</param>
public sealed record RotateScimSecretResult(string Secret, ScimStatus Status);
