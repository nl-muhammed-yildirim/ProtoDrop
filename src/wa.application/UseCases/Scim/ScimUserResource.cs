namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: a stored SCIM user resource, as read back to the client.</summary>
/// <param name="Id">The SCIM resource id.</param>
/// <param name="UserName">SCIM <c>userName</c>.</param>
/// <param name="ExternalId">SCIM <c>externalId</c>, or null.</param>
/// <param name="DisplayName">SCIM <c>displayName</c>, or null.</param>
/// <param name="GivenName">SCIM <c>name.givenName</c>, or null.</param>
/// <param name="FamilyName">SCIM <c>name.familyName</c>, or null.</param>
/// <param name="WorkEmail">The work email value, or null.</param>
/// <param name="Active">SCIM <c>active</c>.</param>
/// <param name="CreatedAtUtc">UTC instant the resource was created.</param>
/// <param name="UpdatedAtUtc">UTC instant the resource last changed.</param>
public sealed record ScimUserResource(
    Guid Id,
    string UserName,
    string? ExternalId,
    string? DisplayName,
    string? GivenName,
    string? FamilyName,
    string? WorkEmail,
    bool Active,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc);
