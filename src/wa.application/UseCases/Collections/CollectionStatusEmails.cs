using System.Diagnostics.CodeAnalysis;
using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>
/// F-COL-005 (FR-029-2): the closed status → contributor email map, plus the durable per-(entry, status) dedup key.
/// T-029-03 / FR-029-3 add Declined / Accepted here: one line and one template folder each.
/// </summary>
public static class CollectionStatusEmails
{
    private static readonly Dictionary<byte, CollectionStatusEmail> ByStatus = new()
    {
        [CollectionEntryStatus.Done] = new("collection_done", "collection-done", "Your submission to {0} is complete."),
    };

    /// <summary>Every mapped email kind (the handler loads their templates at construction).</summary>
    public static IReadOnlyCollection<CollectionStatusEmail> All => ByStatus.Values;

    /// <summary>Finds the contributor email for a status.</summary>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte.</param>
    /// <param name="email">The mapped email when the result is true.</param>
    /// <returns>True when the status sends a contributor email.</returns>
    public static bool TryGet(byte status, [NotNullWhen(true)] out CollectionStatusEmail? email) =>
        ByStatus.TryGetValue(status, out email);

    /// <summary>JobRun key marking that the (entry, status) email was sent: <c>collection-notify:{entryId:n}:{status}</c> (52 chars, JobKey limit 64).</summary>
    /// <param name="entryId">The entry.</param>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte.</param>
    /// <returns>The marker key.</returns>
    public static string NotifiedJobKey(Guid entryId, byte status) => $"collection-notify:{entryId:n}:{status}";
}
