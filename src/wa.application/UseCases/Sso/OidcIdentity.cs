namespace wa.application.UseCases.Sso;

/// <summary>The identity claims of a validated Entra id_token (D3). Never logged or put in telemetry.</summary>
/// <param name="Subject">The <c>sub</c> claim; always present.</param>
/// <param name="Email">The <c>email</c> claim, else <c>preferred_username</c> when it is an address; lowercased; null when neither is usable.</param>
/// <param name="GivenName">The <c>given_name</c> claim.</param>
/// <param name="FamilyName">The <c>family_name</c> claim.</param>
/// <param name="TokenId">The <c>jti</c> claim, else <c>uti</c>; may be null.</param>
/// <param name="EmailDomainVerified">True only when the <c>xms_edov</c> claim is true (DECISION-1 A).</param>
public sealed record OidcIdentity(string Subject, string? Email, string? GivenName, string? FamilyName, string? TokenId, bool EmailDomainVerified);
