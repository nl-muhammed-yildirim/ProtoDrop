namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: outcome of a create.</summary>
/// <param name="Resource">The stored resource.</param>
/// <param name="Action">Event action, always <see cref="wa.domain.Scim.ScimProtocol.ActionCreated"/>.</param>
public sealed record ScimCreateResult(ScimUserResource Resource, string Action);
