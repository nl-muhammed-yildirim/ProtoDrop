namespace wa.application.UseCases.Collections;

/// <summary>US-027-02: outcome of an entry-zip request.</summary>
public enum EntryZipState
{
    /// <summary>The zip exists; a read URL was minted.</summary>
    Ok,

    /// <summary>The zip is being generated; the caller polls.</summary>
    Generating,

    /// <summary>Foreign, unknown, cross-collection or empty entry.</summary>
    NotFound,

    /// <summary>The entry is larger than the owner plan's zip size cap.</summary>
    TooLarge,

    /// <summary>The blob account is unreachable.</summary>
    StorageUnavailable
}
