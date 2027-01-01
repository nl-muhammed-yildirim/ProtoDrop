namespace wa.application.UseCases.Scim;

/// <summary>US-039-01 (D3): the only filter form, <c>userName eq "x"</c> or <c>externalId eq "x"</c>.</summary>
/// <param name="ByExternalId">True to match <c>externalId</c>; false to match <c>userName</c>.</param>
/// <param name="Value">The value to match; the comparison is case-insensitive.</param>
public sealed record ScimUserFilter(bool ByExternalId, string Value);
