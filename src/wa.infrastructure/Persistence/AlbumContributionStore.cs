using Microsoft.EntityFrameworkCore;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.infrastructure.Persistence;

/// <summary>
/// US-036-01: <see cref="IAlbumContributionStore"/> over <see cref="WaDbContext"/>. Registered as a singleton; opens a fresh context per call.
/// </summary>
/// <param name="factory">Factory that creates a short-lived database context per call.</param>
public sealed class AlbumContributionStore(IDbContextFactory<WaDbContext> factory) : IAlbumContributionStore
{
    private readonly IDbContextFactory<WaDbContext> _factory = factory;

    /// <inheritdoc />
    public async Task<Album?> FindAlbumAsync(Guid albumId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<Album>().AsNoTracking().FirstOrDefaultAsync(a => a.Id == albumId, ct);
    }

    /// <inheritdoc />
    public async Task<ContributorToken?> FindTokenAsync(Guid tokenId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        return await db.Set<ContributorToken>().AsNoTracking().FirstOrDefaultAsync(t => t.Id == tokenId, ct);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyDictionary<Guid, AlbumTotals>> GetTotalsAsync(IReadOnlyCollection<Guid> albumIds, CancellationToken ct)
    {
        if (albumIds.Count == 0) return new Dictionary<Guid, AlbumTotals>();

        await using var db = await _factory.CreateDbContextAsync(ct);
        var rows = await db.Set<AlbumItem>()
            .Where(i => albumIds.Contains(i.AlbumId))
            .GroupBy(i => i.AlbumId)
            .Select(g => new { AlbumId = g.Key, Count = g.Count(), Size = g.Sum(i => i.SizeBytes) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => r.AlbumId, r => new AlbumTotals(r.Count, r.Size));
    }

    /// <inheritdoc />
    public async Task<AlbumInviteOutcome> IssueTokenAsync(ContributorToken token, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var album = await LockAlbumAsync(db, token.AlbumId, ct);
        if (album is null) return AlbumInviteOutcome.NotFound;
        if (album.Status == AlbumStatus.Closed) return AlbumInviteOutcome.Closed;

        // One album has one live link (AC-036-5).
        await db.Set<ContributorToken>()
            .Where(t => t.AlbumId == token.AlbumId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, nowUtc), ct);
        db.Set<ContributorToken>().Add(token);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return AlbumInviteOutcome.Issued;
    }

    /// <inheritdoc />
    public async Task<AlbumSaveOutcome> SaveItemsAsync(AlbumItemsToSave items, DateTime nowUtc, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        // Every early return disposes the transaction uncommitted, so it rolls back.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var album = await LockAlbumAsync(db, items.AlbumId, ct);
        if (album is null) return AlbumSaveOutcome.NotFound;

        if (items.ContributorTokenId is { } tokenId)
        {
            var token = await db.Set<ContributorToken>().FirstOrDefaultAsync(t => t.Id == tokenId && t.AlbumId == items.AlbumId, ct);
            if (token is null || token.RevokedAtUtc is not null || token.ExpiresAtUtc <= nowUtc) return AlbumSaveOutcome.LinkUpdated;
            if (album.Status == AlbumStatus.Closed) return AlbumSaveOutcome.Closed;
            token.Name = items.ContributorName;
        }

        await LockOwnerAsync(db, album.OwnerAppUserId, ct);
        var incoming = items.Items.Sum(i => i.SizeBytes);
        if (await StorageMeter.ActiveBytesAsync(db, album.OwnerAppUserId, ct) + incoming > items.StorageQuota)
            return AlbumSaveOutcome.StorageFull;

        var current = db.Set<AlbumItem>().Where(i => i.AlbumId == items.AlbumId);
        if (album.MaxSizeBytes is { } cap && await current.SumAsync(i => i.SizeBytes, ct) + incoming > cap)
            return AlbumSaveOutcome.Full;

        var next = (await current.MaxAsync(i => (int?)i.SortOrder, ct) ?? -1) + 1;
        foreach (var item in items.Items)
            item.SortOrder = next++;

        db.Set<BlobRef>().AddRange(items.Blobs);
        db.Set<AlbumItem>().AddRange(items.Items);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return AlbumSaveOutcome.Saved;
    }

    /// <inheritdoc />
    public async Task<byte?> SetStatusAsync(Guid albumId, Guid ownerId, byte status, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var album = await LockAlbumAsync(db, albumId, ct);
        if (album is null || album.OwnerAppUserId != ownerId) return null;
        if (album.Status != status)
            await db.Set<Album>().Where(a => a.Id == albumId).ExecuteUpdateAsync(s => s.SetProperty(a => a.Status, status), ct);
        await tx.CommitAsync(ct);
        return album.Status;
    }

    /// <inheritdoc />
    public async Task<AlbumCoverOutcome> SetCoverAsync(Guid albumId, Guid ownerId, Guid itemId, CancellationToken ct)
    {
        await using var db = await _factory.CreateDbContextAsync(ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var album = await LockAlbumAsync(db, albumId, ct);
        if (album is null || album.OwnerAppUserId != ownerId) return AlbumCoverOutcome.NotFound;
        var blobRefId = await db.Set<AlbumItem>().AsNoTracking()
            .Where(i => i.AlbumId == albumId && i.Id == itemId)
            .Select(i => (Guid?)i.BlobRefId)
            .FirstOrDefaultAsync(ct);
        if (blobRefId is null) return AlbumCoverOutcome.NotInAlbum;
        if (album.CoverBlobRefId != blobRefId)
            await db.Set<Album>().Where(a => a.Id == albumId).ExecuteUpdateAsync(s => s.SetProperty(a => a.CoverBlobRefId, blobRefId), ct);
        await tx.CommitAsync(ct);
        return AlbumCoverOutcome.Set;
    }

    // The album row under UPDLOCK serialises invites and finalizes of one album, so the link, status and cap checks hold until commit; the quota check is held by the owner lock.
    private static Task<Album?> LockAlbumAsync(WaDbContext db, Guid albumId, CancellationToken ct) =>
        db.Set<Album>()
            .FromSqlRaw("SELECT * FROM [Album] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", albumId)
            .AsNoTracking()
            .FirstOrDefaultAsync(ct);

    // US-034-03: the owner row under UPDLOCK serialises album finalizes across the owner's albums, so the quota re-check holds until commit.
    // Always taken after the album lock (Album -> AppUser); no other transaction locks Album after AppUser.
    private static Task<Guid> LockOwnerAsync(WaDbContext db, Guid ownerId, CancellationToken ct) =>
        db.Set<AppUser>()
            .FromSqlRaw("SELECT * FROM [AppUser] WITH (UPDLOCK, ROWLOCK) WHERE [Id] = {0}", ownerId)
            .AsNoTracking()
            .Select(u => u.Id)
            .FirstOrDefaultAsync(ct);
}
