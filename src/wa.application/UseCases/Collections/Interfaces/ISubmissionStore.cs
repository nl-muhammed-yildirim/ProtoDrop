using wa.domain;

namespace wa.application.UseCases.Collections;

/// <summary>Persistence port for contributor submissions to a collection (US-026-01). Implemented in wa.infrastructure.Persistence.</summary>
public interface ISubmissionStore
{
    /// <summary>Reads the collection behind a public link together with its owner's public name (D-34 rule applied; the owner's email never leaves the store). A deleted owner still has a target, with a null name.</summary>
    /// <param name="linkId">The 8-char link ID.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>The submission target, or null when no collection matches.</returns>
    Task<SubmissionTarget?> FindTargetAsync(string linkId, CancellationToken ct);

    /// <summary>Stores one entry with its blob refs and files in a single transaction.</summary>
    /// <param name="entry">The entry to insert.</param>
    /// <param name="blobRefs">One ref-counted blob per file.</param>
    /// <param name="fileItems">The entry's files, each pointing at one of <paramref name="blobRefs"/>.</param>
    /// <param name="ct">Token that cancels the operation.</param>
    /// <returns>A task that completes when the transaction is committed.</returns>
    Task SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, CancellationToken ct);
}
