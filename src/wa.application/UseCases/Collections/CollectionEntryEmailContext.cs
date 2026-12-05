namespace wa.application.UseCases.Collections;

/// <summary>F-COL-005: everything the contributor status email needs about one entry, its collection and the collection owner.</summary>
/// <param name="EntryId">The entry.</param>
/// <param name="ContributorEmail">Contributor address, lower-cased; null when none was given; PII (TA-9.4).</param>
/// <param name="Status">Current <see cref="wa.domain.CollectionEntryStatus"/> byte of the entry.</param>
/// <param name="CollectionTitle">Collection title (user input, single line).</param>
/// <param name="LinkId">Public link id of the collection.</param>
/// <param name="OwnerEmail">The collection owner's account address; the "sender" for suppression and the unsubscribe token; PII (TA-9.4).</param>
public sealed record CollectionEntryEmailContext(
    Guid EntryId,
    string? ContributorEmail,
    byte Status,
    string CollectionTitle,
    string LinkId,
    string OwnerEmail);
