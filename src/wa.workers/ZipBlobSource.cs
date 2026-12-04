namespace wa.workers;

/// <summary>One file to put into a generated zip.</summary>
/// <param name="BlobPath">Canonical blob path of the file's content.</param>
/// <param name="Name">The original file name; the zip entry name is derived from it (de-duplicated).</param>
public sealed record ZipBlobSource(string BlobPath, string Name);
