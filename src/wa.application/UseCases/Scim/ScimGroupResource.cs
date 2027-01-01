namespace wa.application.UseCases.Scim;

/// <summary>US-039-02: a stored SCIM group resource, as read back to the client.</summary>
/// <param name="Id">The SCIM resource id.</param>
/// <param name="DisplayName">SCIM <c>displayName</c>.</param>
/// <param name="ExternalId">SCIM <c>externalId</c>, or null.</param>
/// <param name="CreatedAtUtc">UTC instant the resource was created.</param>
/// <param name="UpdatedAtUtc">UTC instant the resource last changed.</param>
/// <param name="Members">Ids of the member SCIM user resources; null when the caller asked to leave them out.</param>
public sealed record ScimGroupResource(Guid Id, string DisplayName, string? ExternalId, DateTime CreatedAtUtc, DateTime UpdatedAtUtc, IReadOnlyList<Guid>? Members);
