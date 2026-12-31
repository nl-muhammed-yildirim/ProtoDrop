using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.Transfers;

namespace wa.application.unit.Albums;

/// <summary>Hand-rolled stubs for the US-036-01 handler tests.</summary>
internal sealed class StubContributionStore : IAlbumContributionStore
{
    public List<Album> Albums { get; } = [];
    public List<ContributorToken> Tokens { get; } = [];
    public Dictionary<Guid, AlbumTotals> Totals { get; } = [];
    public List<ContributorToken> Issued { get; } = [];
    public List<AlbumItemsToSave> Saved { get; } = [];
    public AlbumInviteOutcome InviteOutcome { get; set; } = AlbumInviteOutcome.Issued;
    public AlbumSaveOutcome SaveOutcome { get; set; } = AlbumSaveOutcome.Saved;
    public bool ThrowOnSave { get; set; }
    public List<(Guid AlbumId, byte Status)> StatusWrites { get; } = [];
    public List<AlbumItem> Items { get; } = [];
    public List<(Guid AlbumId, Guid BlobRefId)> CoverWrites { get; } = [];

    public Task<Album?> FindAlbumAsync(Guid albumId, CancellationToken ct) => Task.FromResult(Albums.FirstOrDefault(a => a.Id == albumId));

    public Task<ContributorToken?> FindTokenAsync(Guid tokenId, CancellationToken ct) => Task.FromResult(Tokens.FirstOrDefault(t => t.Id == tokenId));

    public Task<IReadOnlyDictionary<Guid, AlbumTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> albumIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<Guid, AlbumTotals>>(Totals.Where(t => albumIds.Contains(t.Key)).ToDictionary(t => t.Key, t => t.Value));

    public Task<AlbumInviteOutcome> IssueTokenAsync(ContributorToken token, DateTime nowUtc, CancellationToken ct)
    {
        if (InviteOutcome == AlbumInviteOutcome.Issued) Issued.Add(token);
        return Task.FromResult(InviteOutcome);
    }

    public Task<AlbumSaveOutcome> SaveItemsAsync(AlbumItemsToSave items, DateTime nowUtc, CancellationToken ct)
    {
        if (ThrowOnSave) throw new InvalidOperationException("save failed");
        if (SaveOutcome == AlbumSaveOutcome.Saved) Saved.Add(items);
        return Task.FromResult(SaveOutcome);
    }

    public Task<byte?> SetStatusAsync(Guid albumId, Guid ownerId, byte status, CancellationToken ct)
    {
        var a = Albums.FirstOrDefault(x => x.Id == albumId);
        if (a is null || a.OwnerAppUserId != ownerId) return Task.FromResult<byte?>(null);
        var prev = a.Status;
        if (prev != status)
        {
            a.Status = status;
            StatusWrites.Add((albumId, status));
        }
        return Task.FromResult<byte?>(prev);
    }

    public Task<AlbumCoverOutcome> SetCoverAsync(Guid albumId, Guid ownerId, Guid itemId, CancellationToken ct)
    {
        var a = Albums.FirstOrDefault(x => x.Id == albumId);
        if (a is null || a.OwnerAppUserId != ownerId) return Task.FromResult(AlbumCoverOutcome.NotFound);
        var item = Items.FirstOrDefault(i => i.AlbumId == albumId && i.Id == itemId);
        if (item is null) return Task.FromResult(AlbumCoverOutcome.NotInAlbum);
        if (a.CoverBlobRefId != item.BlobRefId)
        {
            a.CoverBlobRefId = item.BlobRefId;
            CoverWrites.Add((albumId, item.BlobRefId));
        }
        return Task.FromResult(AlbumCoverOutcome.Set);
    }
}

internal sealed class StubAlbumStore(StubContributionStore source) : IAlbumStore
{
    public Task<Album?> FindByLinkIdAsync(string linkId, CancellationToken ct) => Task.FromResult(source.Albums.FirstOrDefault(a => a.LinkId == linkId));
    public Task<List<Album>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
    public Task AddAsync(Album album, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed class StubOwnerLimits : IOwnerPlanLimits
{
    public LimitsRecord Limits { get; set; } = new() { MaxTransferSize = 1L << 30, MaxSingleFile = 1L << 30, StorageQuota = 1L << 40 };
    public Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct) => Task.FromResult(Limits);
}

internal sealed class StubUsage : ITransferStore
{
    public Task<long> GetWorkspaceActiveStorageBytesAsync(Guid workspaceId, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> GetWorkspaceActiveTransferCountAsync(Guid workspaceId, CancellationToken ct) => throw new NotSupportedException();
    public long Bytes { get; set; }
    public Task<long> GetActiveStorageBytesAsync(Guid ownerId, CancellationToken ct) => Task.FromResult(Bytes);

    public Task<bool> TransferExistsByLinkIdAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
    public Task SaveFinalizeAsync(Transfer transfer, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, IdempotencyKey idempotencyKey, CancellationToken ct) => throw new NotSupportedException();
    public Task<int> GetActiveTransferCountAsync(Guid ownerId, CancellationToken ct) => throw new NotSupportedException();
    public Task<(List<MyTransferRow> Items, string? NextCursor)> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, IReadOnlyCollection<byte>? statuses, CancellationToken ct) => throw new NotSupportedException();
    public Task<GetMyTransferResult?> GetByOwnerAsync(Guid ownerId, Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<MarkDeleteResult?> MarkDeletedAsync(Guid id, Guid ownerId, DateTime deletedAtUtc, CancellationToken ct) => throw new NotSupportedException();
}

internal sealed class StubMinter : IBlobSasMinter
{
    public Uri MintDraftUpload(string draftId, string fileId) => new($"https://blob.test/staging/{draftId}/f/{fileId}");
    public Uri MintRecipientFile(string transferId, string fileId, string respContentDisposition) => throw new NotSupportedException();
    public Uri MintRecipientZip(string transferId) => throw new NotSupportedException();
}

internal sealed class StubBlobs : IBlobStore
{
    private readonly Dictionary<string, long> _sizes = [];
    private readonly Dictionary<string, byte[]> _contents = [];

    public List<string> Copied { get; } = [];
    public List<string> Deleted { get; } = [];

    /// <summary>Stages a thumbnail blob at its draft path.</summary>
    public void SeedContent(Guid draftId, Guid thumbFileId, byte[] bytes) => _contents[BlobPaths.StagingFile(draftId, thumbFileId)] = bytes;

    public void Seed(Guid draftId, FinalizeFile file, long actualSize) => _sizes[BlobPaths.StagingFile(draftId, file.FileId)] = actualSize;

    public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default)
    {
        _sizes[destinationPath] = _sizes[sourcePath];
        Copied.Add(destinationPath);
        return Task.CompletedTask;
    }

    public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) => Task.FromResult(_sizes.GetValueOrDefault(path, -1L));

    public Task DeleteAsync(string path, CancellationToken cancellationToken = default)
    {
        Deleted.Add(path);
        return Task.CompletedTask;
    }

    public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) =>
        _contents.TryGetValue(path, out var bytes) ? Task.FromResult<Stream>(new MemoryStream(bytes)) : throw new FileNotFoundException(path);
    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default) => throw new NotSupportedException();
}

/// <summary>Records what the thumbnail step writes: path, bytes and Content-Type.</summary>
internal sealed class StubContentWriter : IBlobContentWriter
{
    public List<(string Path, byte[] Bytes, string ContentType)> Written { get; } = [];

    public Task UploadAsync(string path, Stream content, string contentType, CancellationToken cancellationToken = default)
    {
        using var ms = new MemoryStream();
        content.CopyTo(ms);
        Written.Add((path, ms.ToArray(), contentType));
        return Task.CompletedTask;
    }
}

internal sealed class StubItemStore(List<AlbumItem> items) : IAlbumItemStore
{
    public int Calls { get; private set; }

    public Task<AlbumItem?> FindCoverAsync(Guid albumId, Guid? coverBlobRefId, CancellationToken ct)
    {
        Calls++;
        var all = items.Where(i => i.AlbumId == albumId).ToList();
        var cover = coverBlobRefId is { } id ? all.FirstOrDefault(i => i.BlobRefId == id) : null;
        return Task.FromResult(cover ?? all.OrderBy(i => i.SortOrder).FirstOrDefault());
    }

    public Task<IReadOnlyDictionary<Guid, AlbumItem>> FindCoversAsync(IReadOnlyCollection<Album> albums, CancellationToken ct)
    {
        Calls++;
        var covers = new Dictionary<Guid, AlbumItem>();
        foreach (var a in albums)
        {
            var all = items.Where(i => i.AlbumId == a.Id).ToList();
            var cover = (a.CoverBlobRefId is { } id ? all.FirstOrDefault(i => i.BlobRefId == id) : null) ?? all.OrderBy(i => i.SortOrder).FirstOrDefault();
            if (cover is not null) covers[a.Id] = cover;
        }

        return Task.FromResult<IReadOnlyDictionary<Guid, AlbumItem>>(covers);
    }

    public Task<List<AlbumItem>> ListAsync(Guid albumId, Guid? excludeItemId, int? afterSortOrder, int take, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(items.Where(i => i.AlbumId == albumId && i.Id != excludeItemId && (afterSortOrder is null || i.SortOrder > afterSortOrder))
            .OrderBy(i => i.SortOrder).Take(take).ToList());
    }

    public Task<AlbumItem?> FindAsync(Guid albumId, Guid itemId, CancellationToken ct)
    {
        Calls++;
        return Task.FromResult(items.FirstOrDefault(i => i.AlbumId == albumId && i.Id == itemId));
    }
}

internal sealed class StubAlbumSasMinter : IAlbumSasMinter
{
    public string? LastDisposition { get; private set; }

    public Uri MintAlbumThumb(Guid albumId, Guid itemId) => new($"https://blob.test/albums/{albumId:N}/thumbs/{itemId:N}?sig=x");

    public Uri MintAlbumFile(Guid albumId, Guid itemId, string respContentDisposition)
    {
        LastDisposition = respContentDisposition;
        return new($"https://blob.test/albums/{albumId:N}/files/{itemId:N}?sig=x");
    }
}

internal sealed class AlbumEvents : IEventPublisher
{
    public List<EventEnvelope> Published { get; } = [];

    public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
    {
        Published.Add(envelope);
        return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
    }
}

internal sealed class FixedTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>One open album, one owner and one live contributor link.</summary>
internal sealed class AlbumWorld
{
    public static readonly byte[] Key = "unit-test-secret-0123456789abcdef0123456789abcdef"u8.ToArray();
    public static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    public AlbumWorld()
    {
        Album = new Album { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "Summer", LinkId = "abcd2345", CreatedAtUtc = Now.UtcDateTime };
        Row = new ContributorToken { Id = Guid.NewGuid(), AlbumId = Album.Id, ExpiresAtUtc = Now.UtcDateTime.AddDays(30) };
        Store.Albums.Add(Album);
        Store.Tokens.Add(Row);
    }

    public Album Album { get; }
    public ContributorToken Row { get; }
    public StubContributionStore Store { get; } = new();
    public ContributorLinkTokens Tokens { get; } = new(Key);
    public StubOwnerLimits Limits { get; } = new();
    public StubUsage Usage { get; } = new();
    public AlbumEvents Events { get; } = new();
    public FixedTime Time { get; } = new(Now);
    public string Link => ContributorLinkToken.Create(Row.Id, Key);
}
