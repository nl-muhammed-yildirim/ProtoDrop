using wa.domain.Scim;

namespace wa.application.UseCases.Organizations;

/// <summary>Turns stored SCIM state into the read model of the card (US-039-03).</summary>
public static class ScimStatusFactory
{
    /// <summary>Builds the status.</summary>
    /// <param name="state">Stored state, or null for an unknown organization.</param>
    /// <param name="baseUrl">The SCIM base URL of the organization.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <returns>The status; inactive when there is no current secret.</returns>
    public static ScimStatus From(ScimSecretState? state, string baseUrl, DateTime nowUtc)
    {
        var active = state?.CurrentHash is not null;
        var previous = active && state!.PreviousHash is not null && state.PreviousExpiresAtUtc > nowUtc ? state.PreviousExpiresAtUtc : null;
        var stale = active && state!.LastSyncAtUtc is { } sync && nowUtc - sync > ScimSecret.StaleAfter;
        return new ScimStatus(active, previous, baseUrl, state?.LastSyncAtUtc, state?.LastRejectedAtUtc, stale, state?.ProvisionedUsers ?? 0, state?.ProvisionedGroups ?? 0, state?.Groups ?? []);
    }
}
