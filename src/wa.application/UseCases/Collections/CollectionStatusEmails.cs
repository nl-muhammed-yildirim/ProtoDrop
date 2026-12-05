using System.Diagnostics.CodeAnalysis;
using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>
/// F-COL-005 (FR-029-2/3/4): the closed status → contributor email map (done, accepted, declined), plus the durable dedup key policy.
/// </summary>
public static class CollectionStatusEmails
{
    private static readonly Dictionary<byte, CollectionStatusEmail> ByStatus = new()
    {
        [CollectionEntryStatus.Accepted] = new("collection_accepted", "collection-accepted", "Your submission to {0} was accepted.", ""),
        [CollectionEntryStatus.Declined] = new("collection_declined", "collection-declined", "Your submission to {0} was declined — you can resubmit.", "?resubmit"),
        [CollectionEntryStatus.Done] = new("collection_done", "collection-done", "Your submission to {0} is complete.", ""),
    };

    /// <summary>Every mapped email kind (the handler loads their templates at construction).</summary>
    public static IReadOnlyCollection<CollectionStatusEmail> All => ByStatus.Values;

    /// <summary>Finds the contributor email for a status.</summary>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte.</param>
    /// <param name="email">The mapped email when the result is true.</param>
    /// <returns>True when the status sends a contributor email.</returns>
    public static bool TryGet(byte status, [NotNullWhen(true)] out CollectionStatusEmail? email) =>
        ByStatus.TryGetValue(status, out email);

    /// <summary>
    /// JobRun key marking that a contributor status email was sent. Done is terminal, so it is keyed per (entry, status):
    /// <c>collection-notify:{entryId:n}:{status}</c> (unchanged from T-029-02). Accepted / Declined are reversible: each transition into
    /// them is its own event, so they are keyed per event (TA-5.2 dedup by eventId): <c>collection-notify-event:{eventId:n}</c>. Both fit JobKey (64).
    /// </summary>
    /// <param name="entryId">The entry.</param>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte.</param>
    /// <param name="eventId">The status_changed event id (one event is one transition).</param>
    /// <returns>The marker key.</returns>
    public static string NotifiedJobKey(Guid entryId, byte status, Guid eventId) =>
        status == CollectionEntryStatus.Done
            ? $"collection-notify:{entryId:n}:{status}"
            : $"collection-notify-event:{eventId:n}";
}
