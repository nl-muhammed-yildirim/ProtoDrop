using wa.application.Ports;

namespace wa.workers.unit;

/// <summary>In-memory <see cref="IBlobStore"/> (path to bytes) that records uploads, downloads and deletes; <see cref="FailDownloadOf"/> makes one path throw.</summary>
internal sealed class InMemoryBlobStore : IBlobStore, IBlobIfAbsentWriter
{
    public Dictionary<string, byte[]> Blobs { get; } = new(StringComparer.Ordinal);
    public List<string> Downloads { get; } = [];
    public List<string> Uploads { get; } = [];
    public List<string> Deletes { get; } = [];
    public string? FailDownloadOf { get; set; }
    public Action<string>? OnBeforeTryUpload { get; set; }

    public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        content.CopyTo(ms);
        Blobs[path] = ms.ToArray();
        Uploads.Add(path);
        return Task.CompletedTask;
    }

    public Task<bool> TryUploadIfAbsentAsync(string path, Stream content, CancellationToken cancellationToken = default)
    {
        OnBeforeTryUpload?.Invoke(path);
        if (Blobs.ContainsKey(path)) return Task.FromResult(false);
        UploadAsync(path, content, cancellationToken);
        return Task.FromResult(true);
    }

    public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default)
    {
        Downloads.Add(path);
        if (path == FailDownloadOf) throw new IOException("download failed");
        return Task.FromResult<Stream>(new MemoryStream(Blobs[path]));
    }

    public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult((long)Blobs[path].Length);
    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(Blobs.ContainsKey(path));

    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        Blobs.Remove(path);
        Deletes.Add(path);
        return Task.CompletedTask;
    }
}
