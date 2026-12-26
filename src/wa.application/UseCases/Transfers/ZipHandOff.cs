namespace wa.application.UseCases.Transfers;

/// <summary>
/// Shared contract between the API caller (<see cref="GetDownloadAllUrlHandler"/>) and the f-zip HTTP trigger
/// (TA-6.6 step 1): one definition of the route so the two sides cannot drift. Also covers the per-entry collection
/// trigger (US-027-02).
/// </summary>
public static class ZipHandOff
{
    /// <summary>
    /// The Functions host route prefix. The workers' host.json sets no <c>extensions.http.routePrefix</c>, so the host
    /// default <c>api</c> applies; if that setting is ever added, this value must change with it.
    /// </summary>
    public const string RoutePrefix = "api";

    /// <summary>Route template of the f-zip HTTP trigger, relative to the host prefix.</summary>
    public const string Route = "zip/{transferId}";

    /// <summary>Builds the absolute URL the API posts to in order to start zip generation.</summary>
    /// <param name="baseUrl">Configured <c>Wa:ZipFunction:BaseUrl</c> (host root, no <c>/api</c>).</param>
    /// <param name="transferId">Id of the transfer to zip.</param>
    /// <returns><c>{baseUrl}/api/zip/{id:n}</c> with exactly one slash between segments.</returns>
    public static string BuildTriggerUrl(string baseUrl, Guid transferId) =>
        $"{baseUrl.TrimEnd('/')}/{RoutePrefix}/{Route.Replace("{transferId}", transferId.ToString("n"), StringComparison.Ordinal)}";

    /// <summary>Route template of the f-zip per-entry HTTP trigger (US-027-02), relative to the host prefix; four segments, so it cannot collide with <see cref="Route"/>.</summary>
    public const string EntryRoute = "zip/collections/{collectionId}/entries/{entryId}";

    /// <summary>Builds the absolute URL the API posts to in order to start generation of one collection entry's zip.</summary>
    /// <param name="baseUrl">Configured <c>Wa:ZipFunction:BaseUrl</c> (host root, no <c>/api</c>).</param>
    /// <param name="collectionId">Id of the collection.</param>
    /// <param name="entryId">Id of the entry to zip.</param>
    /// <returns><c>{baseUrl}/api/zip/collections/{cid:n}/entries/{eid:n}</c> with exactly one slash between segments.</returns>
    public static string BuildEntryTriggerUrl(string baseUrl, Guid collectionId, Guid entryId) =>
        $"{baseUrl.TrimEnd('/')}/{RoutePrefix}/{EntryRoute.Replace("{collectionId}", collectionId.ToString("n"), StringComparison.Ordinal).Replace("{entryId}", entryId.ToString("n"), StringComparison.Ordinal)}";

    /// <summary>Route template of the f-zip final-document HTTP trigger (US-033-01), relative to the host prefix; three segments after <c>zip/</c>, so it cannot collide with the other routes.</summary>
    public const string DocumentFinalRoute = "zip/documents/{documentId}/final";

    /// <summary>Builds the absolute URL the API posts to in order to start generation of a document's final PDF.</summary>
    /// <param name="baseUrl">Configured <c>Wa:ZipFunction:BaseUrl</c> (host root, no <c>/api</c>).</param>
    /// <param name="documentId">Id of the completed document.</param>
    /// <returns><c>{baseUrl}/api/zip/documents/{id:n}/final</c> with exactly one slash between segments.</returns>
    public static string BuildDocumentFinalTriggerUrl(string baseUrl, Guid documentId) =>
        $"{baseUrl.TrimEnd('/')}/{RoutePrefix}/{DocumentFinalRoute.Replace("{documentId}", documentId.ToString("n"), StringComparison.Ordinal)}";
}
