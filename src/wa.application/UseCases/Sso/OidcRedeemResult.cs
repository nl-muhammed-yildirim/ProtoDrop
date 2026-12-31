namespace wa.application.UseCases.Sso;

/// <summary>Result of redeeming an authorization code (D3).</summary>
/// <param name="Outcome">Ok, BadToken or Upstream.</param>
/// <param name="Identity">The token's identity claims; non-null only when <paramref name="Outcome"/> is Ok.</param>
public sealed record OidcRedeemResult(SsoTestOutcome Outcome, OidcIdentity? Identity);
