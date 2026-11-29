namespace wa.domain.Collections;

/// <summary>What an owner-requested entry status change amounts to (US-027-03), decided by <see cref="EntryStatusRules.Decide"/>.</summary>
public enum EntryStatusDecision
{
    /// <summary>The change is allowed and must be stored.</summary>
    Apply,

    /// <summary>The entry already has the requested status; nothing is stored or announced.</summary>
    NoOp,

    /// <summary>The change is forbidden: Done is terminal (EC-027-3, US-029-01).</summary>
    Rejected
}
