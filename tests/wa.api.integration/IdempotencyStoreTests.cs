using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using wa.application.Ports;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// #863 (TA-4.1.5): the key lock against real SQL — pending-row claim, single-winner takeover, release and completion.
/// </summary>
public class IdempotencyStoreTests : IAsyncLifetime
{
    private WaDbContext _db = null!;
    private IdempotencyStore _store = null!;

    public async Task InitializeAsync()
    {
        var container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await container.StartAsync();
        var options = new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(container.GetConnectionString()).Options;
        _db = new WaDbContext(options);
        await _db.Database.MigrateAsync();
        _store = new IdempotencyStore(new AppDbContextFactory(options), TimeProvider.System);
    }

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task Claim_NewKey_InsertsPendingRow_SecondClaimLoses()
    {
        Assert.True(await _store.TryClaimAsync("c1", null, CancellationToken.None));
        Assert.False(await _store.TryClaimAsync("c1", null, CancellationToken.None));

        var entry = await _store.FindAsync("c1", CancellationToken.None);
        Assert.NotNull(entry);
        Assert.True(entry!.IsPending);
    }

    [Fact]
    public async Task Claim_StalePending_TakenOverOnce()
    {
        var stale = DateTime.UtcNow.AddMinutes(-11);
        _db.Set<IdempotencyKey>().Add(new IdempotencyKey { Key = "c2", ResultJson = null, StatusCode = 0, CreatedAtUtc = stale, ExpiresAtUtc = stale.AddHours(24) });
        await _db.SaveChangesAsync();
        var seen = await _store.FindAsync("c2", CancellationToken.None);

        var first = await _store.TryClaimAsync("c2", seen, CancellationToken.None);
        var second = await _store.TryClaimAsync("c2", seen, CancellationToken.None);

        Assert.True(first);
        Assert.False(second); // the row now carries a fresh CreatedAtUtc, so the same "seen" no longer matches
    }

    [Fact]
    public async Task Claim_CompletedFreshRow_IsNeverTakenOver()
    {
        await _store.SaveAsync("c3", "{}", 201, CancellationToken.None);
        var seen = await _store.FindAsync("c3", CancellationToken.None);

        Assert.False(await _store.TryClaimAsync("c3", seen, CancellationToken.None));
        Assert.Equal("{}", (await _store.FindAsync("c3", CancellationToken.None))!.ResultJson);
    }

    [Fact]
    public async Task Release_DeletesPendingOnly()
    {
        Assert.True(await _store.TryClaimAsync("c4", null, CancellationToken.None));
        await _store.ReleaseAsync("c4", CancellationToken.None);
        Assert.Null(await _store.FindAsync("c4", CancellationToken.None));

        await _store.SaveAsync("c5", "{\"a\":1}", 201, CancellationToken.None);
        await _store.ReleaseAsync("c5", CancellationToken.None);
        Assert.NotNull(await _store.FindAsync("c5", CancellationToken.None));
    }

    [Fact]
    public async Task Save_CompletesPendingRow_FindReturnsBody()
    {
        Assert.True(await _store.TryClaimAsync("c6", null, CancellationToken.None));

        await _store.SaveAsync("c6", "{\"ok\":true}", 201, CancellationToken.None);

        var entry = await _store.FindAsync("c6", CancellationToken.None);
        Assert.NotNull(entry);
        Assert.False(entry!.IsPending);
        Assert.Equal("{\"ok\":true}", entry.ResultJson);
        Assert.Equal(201, entry.StatusCode);
    }
}
