namespace wa.application.Blob;

/// <summary>
/// TA-3.5 — the single source of truth for on-storage layout. Every blob path
/// in the codebase comes from this helper (no string interpolation outside it);
/// a new row is an architecture change (TA-3.5 table + ADR note).
/// </summary>
public static class BlobPaths
{
    /// <summary>Staging container name (TA-3.5).</summary>
    public const string StagingContainer = "staging";

    /// <summary>Transfers container name (TA-3.5).</summary>
    public const string TransfersContainer = "transfers";

    /// <summary>Exports container name (US-047-01, TA-3.5 data-export row).</summary>
    public const string ExportsContainer = "exports";

    /// <summary>Avatars container name (US-021-04, TA-3.5 avatars row).</summary>
    public const string AvatarsContainer = "avatars";

    /// <summary>Collections container name (US-026-01, TA-3.5 collections row); no lifecycle rule.</summary>
    public const string CollectionsContainer = "collections";

    /// <summary>Albums container name (US-036-01, TA-3.5 albums row); no lifecycle rule.</summary>
    public const string AlbumsContainer = "albums";

    /// <summary>Documents container name (US-030-01, TA-3.5 documents row); no lifecycle rule.</summary>
    public const string DocumentsContainer = "documents";

    /// <summary>
    /// TA-3.5 documents row (US-030-01): the PDF sent for signature, copied from staging by the server-side blob copy on create. Lifetime: with the document (no lifecycle rule).
    /// </summary>
    /// <param name="documentId">The document that owns the file.</param>
    /// <returns>The blob path <c>documents/{documentId}/source.pdf</c> (GUID in compact "N" form).</returns>
    public static string DocumentSource(Guid documentId)
        => $"{DocumentsContainer}/{documentId:N}/source.pdf";

    /// <summary>
    /// TA-3.5 documents row (US-031-01): the signature image of one signer. Draw and Type are PNG; an upload keeps its own bytes and Content-Type under the same name. Lifetime: with the document.
    /// </summary>
    /// <param name="documentId">The signed document.</param>
    /// <param name="recipientId">The signer row.</param>
    /// <returns>The blob path <c>documents/{documentId}/signatures/{recipientId}.png</c> (GUIDs in compact "N" form).</returns>
    public static string DocumentSignature(Guid documentId, Guid recipientId)
        => $"{DocumentsContainer}/{documentId:N}/signatures/{recipientId:N}.png";

    /// <summary>
    /// TA-3.5 documents row (US-033-01): the final PDF with every signature and its date stamp merged in. Lifetime: with the document.
    /// </summary>
    /// <param name="documentId">The completed document.</param>
    /// <returns>The blob path <c>documents/{documentId}/final.pdf</c> (GUID in compact "N" form).</returns>
    public static string DocumentFinal(Guid documentId)
        => $"{DocumentsContainer}/{documentId:N}/final.pdf";

    /// <summary>
    /// TA-3.5 documents row (US-033-01): zero-byte marker that records the final-document failure was already published, so repeat polls do not flood <c>document.final_failed</c>. Lifetime: with the document.
    /// </summary>
    /// <param name="documentId">The completed document.</param>
    /// <returns>The blob path <c>documents/{documentId}/final.failed</c> (GUID in compact "N" form).</returns>
    public static string DocumentFinalFailedMarker(Guid documentId)
        => $"{DocumentsContainer}/{documentId:N}/final.failed";

    /// <summary>
    /// TA-3.5 albums row (US-036-01): a file copied from staging into an album by the server-side blob copy on contribution finalize. Lifetime: with the album (no lifecycle rule).
    /// </summary>
    /// <param name="albumId">The album that received the file.</param>
    /// <param name="itemId">Id of the album item.</param>
    /// <returns>The blob path <c>albums/{albumId}/files/{itemId}</c> (GUIDs in compact "N" form).</returns>
    public static string AlbumFile(Guid albumId, Guid itemId)
        => $"albums/{albumId:N}/files/{itemId:N}";

    /// <summary>
    /// TA-3.5 avatars row (US-021-04): the org logo of one user. Lifetime: with the user (deleted with the account); no lifecycle rule.
    /// </summary>
    /// <param name="userId">Owner of the logo.</param>
    /// <returns>The container-relative blob path <c>avatars/{userId}/logo</c> (GUID in compact "N" form).</returns>
    public static string OrgLogo(Guid userId)
        => $"avatars/{userId:N}/logo";

    /// <summary>
    /// TA-3.5 staging row: a file staged against a draft — the browser uploads here as block blobs before finalize creates the transfer. Lifetime: 24 h lifecycle (safety net). The only path exercised at M0 (AC-055-3).
    /// </summary>
    /// <param name="draftId">Draft transfer the upload belongs to.</param>
    /// <param name="fileId">Client-side file id within the draft.</param>
    /// <returns>The blob path <c>staging/{draftId}/f/{fileId}</c> (GUIDs in compact "N" form).</returns>
    public static string StagingFile(Guid draftId, Guid fileId)
        => $"staging/{draftId:N}/f/{fileId:N}";

    /// <summary>
    /// TA-3.5 transfer-file row: a file moved from staging into a transfer by the server-side blob copy on finalize (T-010). Lifetime: with the transfer (job).
    /// </summary>
    /// <param name="transferId">The finalized transfer.</param>
    /// <param name="fileId">Id of the file within the transfer.</param>
    /// <returns>The blob path <c>transfers/{transferId}/files/{fileId}</c> (GUIDs in compact "N" form).</returns>
    public static string TransferFile(Guid transferId, Guid fileId)
        => $"transfers/{transferId:N}/files/{fileId:N}";

    /// <summary>
    /// TA-3.5 albums row (US-036-02, D-39): the 300 px thumbnail of one album item, written by the server after it checked size and type. Lifetime: with the album (no lifecycle rule).
    /// </summary>
    /// <param name="albumId">The album that holds the item.</param>
    /// <param name="itemId">The album item the thumbnail belongs to.</param>
    /// <returns>The blob path <c>albums/{albumId}/thumbs/{itemId}</c> (GUIDs in compact "N" form).</returns>
    public static string AlbumThumb(Guid albumId, Guid itemId)
        => $"albums/{albumId:N}/thumbs/{itemId:N}";

    /// <summary>
    /// TA-3.5 collections row (US-026-01): a file copied from staging into a collection entry by the server-side blob copy on submission finalize. Lifetime: until the collection lifecycle removes it (no lifecycle rule).
    /// </summary>
    /// <param name="collectionId">The collection that received the entry.</param>
    /// <param name="entryId">The submitted entry.</param>
    /// <param name="fileId">Id of the file within the entry.</param>
    /// <returns>The blob path <c>collections/{collectionId}/entries/{entryId}/files/{fileId}</c> (GUIDs in compact "N" form).</returns>
    public static string CollectionEntryFile(Guid collectionId, Guid entryId, Guid fileId)
        => $"collections/{collectionId:N}/entries/{entryId:N}/files/{fileId:N}";

    /// <summary>
    /// TA-3.5 collections row (US-027-02): the per-entry zip produced by the zip function so the owner downloads one person's files together. Lifetime: with the entry (no lifecycle rule).
    /// </summary>
    /// <param name="collectionId">The collection that received the entry.</param>
    /// <param name="entryId">The submitted entry whose files are zipped.</param>
    /// <returns>The blob path <c>collections/{collectionId}/entries/{entryId}/all.zip</c> (GUIDs in compact "N" form).</returns>
    public static string CollectionEntryZip(Guid collectionId, Guid entryId)
        => $"collections/{collectionId:N}/entries/{entryId:N}/all.zip";

    /// <summary>
    /// TA-3.5 transfer-zip row: the whole-transfer zip produced by the zip function (T-017). Lifetime: with the transfer (job).
    /// </summary>
    /// <param name="transferId">The transfer whose files are zipped.</param>
    /// <returns>The blob path <c>transfers/{transferId}/all.zip</c>.</returns>
    public static string TransferZip(Guid transferId)
        => $"transfers/{transferId:N}/all.zip";

    /// <summary>
    /// TA-3.5 data-export row (US-047-01): the GDPR export zip built by f-data-export. Lifetime: 7 days, purged by the same job.
    /// </summary>
    /// <param name="userId">The user the export belongs to.</param>
    /// <param name="exportId">The export request id.</param>
    /// <returns>The blob path <c>exports/{userId}/{exportId}.zip</c>.</returns>
    public static string DataExportZip(Guid userId, Guid exportId)
        => $"exports/{userId:N}/{exportId:N}.zip";
}
