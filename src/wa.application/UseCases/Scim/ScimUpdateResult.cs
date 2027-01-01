namespace wa.application.UseCases.Scim;

/// <summary>US-039-01: outcome of an update.</summary>
/// <param name="Resource">The resource after the update, or null when it does not exist in the organization.</param>
/// <param name="Changed">True when a stored column differs from before.</param>
/// <param name="Action">Event action when <paramref name="Changed"/> is true, otherwise null.</param>
public sealed record ScimUpdateResult(ScimUserResource? Resource, bool Changed, string? Action);
