namespace wa.application.UseCases.Sso;

/// <summary>Result of reading the authorize endpoint from the discovery document.</summary>
/// <param name="Outcome"><see cref="SsoTestOutcome.Ok"/> when the endpoint was found; otherwise why not.</param>
/// <param name="AuthorizeEndpoint">The authorization endpoint URL; null unless <paramref name="Outcome"/> is Ok.</param>
public sealed record OidcAuthorizeLookup(SsoTestOutcome Outcome, string? AuthorizeEndpoint);
