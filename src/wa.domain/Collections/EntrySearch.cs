namespace wa.domain.Collections;

/// <summary>
/// US-027-04 (FR-027-4): pure rules for finding a submission in the owner's dashboard: the relevance rank of a search match
/// and the status filter wire parsing. The store's SQL CASE mirrors <see cref="Rank"/> (case-insensitivity comes from the CI_AS column collation).
/// </summary>
public static class EntrySearch
{
    /// <summary>The sender email equals the search term.</summary>
    public const int RankExactEmail = 3;

    /// <summary>The sender name contains the search term.</summary>
    public const int RankName = 2;

    /// <summary>The sender email contains the search term.</summary>
    public const int RankEmail = 1;

    /// <summary>Reference definition of the relevance rank: exact email, then name match, then partial email match; 0 means no match.</summary>
    /// <param name="term">The normalized search term.</param>
    /// <param name="senderName">The entry's sender name, null for an anonymous sender.</param>
    /// <param name="senderEmail">The entry's sender email, null when none was given.</param>
    /// <returns>One of <see cref="RankExactEmail"/>, <see cref="RankName"/>, <see cref="RankEmail"/> or 0.</returns>
    public static int Rank(string term, string? senderName, string? senderEmail)
    {
        if (senderEmail is not null && string.Equals(senderEmail, term, StringComparison.OrdinalIgnoreCase)) return RankExactEmail;
        if (senderName is not null && senderName.Contains(term, StringComparison.OrdinalIgnoreCase)) return RankName;
        if (senderEmail is not null && senderEmail.Contains(term, StringComparison.OrdinalIgnoreCase)) return RankEmail;
        return 0;
    }

    /// <summary>Parses the <c>status</c> query value; matched exactly (lower case).</summary>
    /// <param name="wire">Raw query value; null, empty or <c>all</c> means no filter.</param>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte, or null for no filter, when the result is true.</param>
    /// <returns>True when <paramref name="wire"/> is a valid filter value.</returns>
    public static bool TryParseStatusFilter(string? wire, out byte? status)
    {
        switch (wire)
        {
            case null or "" or "all": status = null; return true;
            case "received": status = CollectionEntryStatus.Received; return true;
            case "accepted": status = CollectionEntryStatus.Accepted; return true;
            case "declined": status = CollectionEntryStatus.Declined; return true;
            case "done": status = CollectionEntryStatus.Done; return true;
            default: status = null; return false;
        }
    }
}
