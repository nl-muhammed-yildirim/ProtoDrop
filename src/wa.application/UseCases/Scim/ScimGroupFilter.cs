namespace wa.application.UseCases.Scim;

/// <summary>US-039-02 (G10): the only filter forms of a group list, <c>displayName eq "x"</c> or <c>externalId eq "x"</c>.</summary>
/// <param name="ByExternalId">True to match <c>externalId</c>; false to match <c>displayName</c>.</param>
/// <param name="Value">The value to match; the comparison is case-insensitive.</param>
public sealed record ScimGroupFilter(bool ByExternalId, string Value);
