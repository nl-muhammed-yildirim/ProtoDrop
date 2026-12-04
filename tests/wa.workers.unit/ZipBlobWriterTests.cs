using System.IO.Compression;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace wa.workers.unit;

/// <summary>US-027-02: the streaming zip core shared by both f-zip triggers — order, de-dup names, exact bytes, failure semantics.</summary>
public class ZipBlobWriterTests
{
    private const string ZipPath = "collections/c/entries/e/all.zip";

    private static ZipBlobSource Source(InMemoryBlobStore store, string blobPath, string name, byte[] content)
    {
        store.Blobs[blobPath] = content;
        return new ZipBlobSource(blobPath, name);
    }

    private static Dictionary<string, byte[]> ReadZip(byte[] zipBytes)
    {
        using var zip = new ZipArchive(new MemoryStream(zipBytes), ZipArchiveMode.Read);
        return zip.Entries.ToDictionary(e => e.FullName, e =>
        {
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        });
    }

    [Fact]
    public async Task Writes_AllSources_InOrder_WithDedupNames()
    {
        var store = new InMemoryBlobStore();
        var sources = new[]
        {
            Source(store, "b/1", "a.pdf", [1, 2, 3]),
            Source(store, "b/2", "a.pdf", [4, 5]),
            Source(store, "b/3", "b.txt", [6]),
        };

        await ZipBlobWriter.WriteAsync(store, ZipPath, sources, NullLogger.Instance, CancellationToken.None);

        Assert.Equal([ZipPath], store.Uploads);
        Assert.Equal(["b/1", "b/2", "b/3"], store.Downloads);
        using var zip = new ZipArchive(new MemoryStream(store.Blobs[ZipPath]), ZipArchiveMode.Read);
        Assert.Equal(["a.pdf", "a_1.pdf", "b.txt"], zip.Entries.Select(e => e.FullName).ToArray());
        var content = ReadZip(store.Blobs[ZipPath]);
        Assert.Equal<byte>([1, 2, 3], content["a.pdf"]);
        Assert.Equal<byte>([4, 5], content["a_1.pdf"]);
        Assert.Equal<byte>([6], content["b.txt"]);
    }

    [Fact]
    public async Task ZeroByteFile_IsAnEmptyEntry()
    {
        var store = new InMemoryBlobStore();
        var sources = new[] { Source(store, "b/1", "empty.txt", []) };

        await ZipBlobWriter.WriteAsync(store, ZipPath, sources, NullLogger.Instance, CancellationToken.None);

        var content = ReadZip(store.Blobs[ZipPath]);
        Assert.Equal(["empty.txt"], content.Keys.ToArray());
        Assert.Empty(content["empty.txt"]);
    }

    [Fact]
    public async Task DownloadFailure_Propagates_NoUpload()
    {
        var store = new InMemoryBlobStore { FailDownloadOf = "b/2" };
        var sources = new[]
        {
            Source(store, "b/1", "a.txt", [1]),
            Source(store, "b/2", "b.txt", [2]),
        };

        await Assert.ThrowsAsync<IOException>(() => ZipBlobWriter.WriteAsync(store, ZipPath, sources, NullLogger.Instance, CancellationToken.None));

        Assert.Empty(store.Uploads);
    }
}
