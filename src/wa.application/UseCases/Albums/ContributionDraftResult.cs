namespace wa.application.UseCases.Albums;

/// <summary>POST /api/v1/albums/{id}/contributions/draft result (TA-4.2 #42, US-036-02): one staging slot per file plus one for its thumbnail.</summary>
/// <param name="DraftId">Id of the new draft; the upload blobs are staged under it.</param>
/// <param name="ExpiresInSec">Seconds the upload URLs stay valid (two hours).</param>
/// <param name="Files">One slot per requested file, in request order.</param>
/// <param name="ThumbMaxBytes">Largest thumbnail the server keeps (ALBUM_THUMB_MAX_SIZE); the client makes its thumbnail fit.</param>
public sealed record ContributionDraftResult(Guid DraftId, int ExpiresInSec, IReadOnlyList<ContributionDraftFile> Files, int ThumbMaxBytes);

/// <summary>Upload slots of one file of an album draft.</summary>
/// <param name="FileId">Id of the file within the draft.</param>
/// <param name="UploadUrl">Write URL of the file.</param>
/// <param name="ThumbFileId">Id of the thumbnail slot within the draft.</param>
/// <param name="ThumbUploadUrl">Write URL of the thumbnail (same staging container and TTL as the file).</param>
public sealed record ContributionDraftFile(Guid FileId, Uri UploadUrl, Guid ThumbFileId, Uri ThumbUploadUrl);
