namespace wa.application.Ports;

/// <summary>US-033-01: create-only upload — the write succeeds only when no blob exists at the path, so exactly one of several concurrent writers wins.</summary>
public interface IBlobIfAbsentWriter
{
    /// <summary>Uploads a blob only when none exists at the path; never overwrites.</summary>
    /// <param name="path">Canonical blob path, container first (see <see cref="Blob.BlobPaths"/>).</param>
    /// <param name="content">The stream to upload. Not disposed by this method — the caller owns it.</param>
    /// <param name="cancellationToken">Token that cancels the operation.</param>
    /// <returns><see langword="true"/> when this call created the blob; <see langword="false"/> when a blob already existed (nothing was written).</returns>
    Task<bool> TryUploadIfAbsentAsync(string path, Stream content, CancellationToken cancellationToken = default);
}
