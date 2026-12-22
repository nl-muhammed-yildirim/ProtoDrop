namespace wa.application.UseCases.Collections;

/// <summary>F-COL-005: reads the contributor-email context of an entry and keeps the durable "already emailed" marker per transition (key policy: <see cref="CollectionStatusEmails.NotifiedJobKey"/>).</summary>
public interface ICollectionEmailStore
{
    /// <summary>Loads the entry with its collection and owner.</summary>
    /// <param name="collectionId">Collection the entry must belong to.</param>
    /// <param name="entryId">The entry.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the entry is not in that collection or the owner row is missing.</returns>
    Task<CollectionEntryEmailContext?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct);

    /// <summary>Loads what the collector "new submission" email needs (FR-029-7).</summary>
    /// <param name="collectionId">Collection the entry must belong to.</param>
    /// <param name="entryId">The entry.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The context; null when the entry is not in that collection or the owner row is missing.</returns>
    Task<CollectionSubmissionEmailContext?> GetSubmissionAsync(Guid collectionId, Guid entryId, CancellationToken ct);

    /// <summary>Checks whether the email behind the marker key was already sent.</summary>
    /// <param name="markerKey">The key from <see cref="CollectionStatusEmails.NotifiedJobKey"/>.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>True when the marker exists.</returns>
    Task<bool> WasNotifiedAsync(string markerKey, CancellationToken ct);

    /// <summary>Records that the email behind the marker key was sent. Idempotent: a second mark is a no-op.</summary>
    /// <param name="markerKey">The key from <see cref="CollectionStatusEmails.NotifiedJobKey"/>.</param>
    /// <param name="nowUtc">UTC instant stored as the lock and finish time of the marker.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    Task MarkNotifiedAsync(string markerKey, DateTime nowUtc, CancellationToken ct);
}
