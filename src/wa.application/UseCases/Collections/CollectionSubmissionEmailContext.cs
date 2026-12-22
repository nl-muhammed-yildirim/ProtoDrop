namespace wa.application.UseCases.Collections;

/// <summary>F-COL-005 (FR-029-7): everything the collector "new submission" email needs about one entry and its collection owner.</summary>
/// <param name="EntryId">The entry.</param>
/// <param name="ContributorName">Name the contributor gave; null when none; user input and PII (TA-9.4).</param>
/// <param name="CollectionTitle">Collection title (user input, single line).</param>
/// <param name="OwnerAppUserId">The collection owner's account id; input of the owner notification gate (TA-6.7 #7).</param>
/// <param name="OwnerEmail">The collection owner's account address; the recipient, the suppression key and the unsubscribe token subject; PII (TA-9.4).</param>
public sealed record CollectionSubmissionEmailContext(
    Guid EntryId,
    string? ContributorName,
    string CollectionTitle,
    Guid OwnerAppUserId,
    string OwnerEmail);
