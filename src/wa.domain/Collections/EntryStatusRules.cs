namespace wa.domain.Collections;

/// <summary>Pure rules for the owner changing a collection entry's status (FR-027-3, US-027-03).</summary>
public static class EntryStatusRules
{
    /// <summary>
    /// Decides a status change. Done is terminal: Done to Done is a no-op and Done to anything else is rejected.
    /// Equal statuses are a no-op; every other pair applies (Declined may be re-accepted, EC-027-3).
    /// </summary>
    /// <param name="from">The stored <see cref="CollectionEntryStatus"/> byte.</param>
    /// <param name="to">The requested <see cref="CollectionEntryStatus"/> byte.</param>
    /// <returns>The <see cref="EntryStatusDecision"/>.</returns>
    public static EntryStatusDecision Decide(byte from, byte to)
    {
        if (from == to) return EntryStatusDecision.NoOp;
        if (from == CollectionEntryStatus.Done) return EntryStatusDecision.Rejected;
        return EntryStatusDecision.Apply;
    }

    /// <summary>Parses an owner action; only <c>accepted</c>, <c>declined</c> and <c>done</c> are allowed, matched exactly (case-sensitive).</summary>
    /// <param name="wire">The raw status from the request body.</param>
    /// <param name="status">The matching <see cref="CollectionEntryStatus"/> byte when the result is true.</param>
    /// <returns>True when <paramref name="wire"/> is one of the three allowed targets.</returns>
    public static bool TryParseTarget(string? wire, out byte status)
    {
        switch (wire)
        {
            case "accepted": status = CollectionEntryStatus.Accepted; return true;
            case "declined": status = CollectionEntryStatus.Declined; return true;
            case "done": status = CollectionEntryStatus.Done; return true;
            default: status = 0; return false;
        }
    }

    /// <summary>Maps the stored entry status byte to its wire name.</summary>
    /// <param name="status">The <see cref="CollectionEntryStatus"/> byte.</param>
    /// <returns><c>received</c>, <c>accepted</c>, <c>declined</c> or <c>done</c> (unknown values map to <c>done</c>).</returns>
    public static string WireName(byte status) => status switch
    {
        CollectionEntryStatus.Received => "received",
        CollectionEntryStatus.Accepted => "accepted",
        CollectionEntryStatus.Declined => "declined",
        _ => "done"
    };
}
