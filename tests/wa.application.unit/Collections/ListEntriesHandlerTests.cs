using wa.application.UseCases.Collections;
using wa.domain.Transfers;

namespace wa.application.unit.Collections;

/// <summary>US-027-01 (FR-027-5): cursor decoding and store hand-off of the owner's entry list.</summary>
public class ListEntriesHandlerTests
{
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly Guid CollectionId = Guid.NewGuid();

    [Fact]
    public async Task NoCursor_PassesNullsAndLimit()
    {
        var store = new StubStore(Page());

        var r = await new ListEntriesHandler(store).Handle(new ListEntriesQuery(Owner, CollectionId, null, 25), CancellationToken.None);

        Assert.Same(store.Result, r);
        Assert.Equal(Owner, store.OwnerId);
        Assert.Equal(CollectionId, store.StoredCollectionId);
        Assert.Null(store.AfterUtc);
        Assert.Null(store.AfterId);
        Assert.Equal(25, store.Limit);
    }

    [Fact]
    public async Task Cursor_DecodedIntoAfterValues()
    {
        var at = new DateTime(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);
        var id = Guid.NewGuid();
        var store = new StubStore(Page());

        await new ListEntriesHandler(store).Handle(new ListEntriesQuery(Owner, CollectionId, CursorCodec.Encode(at, id), 5), CancellationToken.None);

        Assert.Equal(at, store.AfterUtc);
        Assert.Equal(id, store.AfterId);
        Assert.Equal(5, store.Limit);
    }

    [Fact]
    public async Task MalformedCursor_Throws_StoreNotCalled()
    {
        var store = new StubStore(Page());

        await Assert.ThrowsAsync<CursorFormatException>(() =>
            new ListEntriesHandler(store).Handle(new ListEntriesQuery(Owner, CollectionId, "!!!", 25), CancellationToken.None));

        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task StoreReturnsNull_ReturnsNull()
    {
        var store = new StubStore(null);

        var r = await new ListEntriesHandler(store).Handle(new ListEntriesQuery(Owner, CollectionId, null, 25), CancellationToken.None);

        Assert.Null(r);
    }

    [Fact]
    public void PageSize_Is25_TA_4_1_4() => Assert.Equal(25, ListEntriesQuery.PageSize);

    private static ListEntriesResult Page() =>
        new(new CollectionDashboardHeader(CollectionId, "T", "abcd2345", 0, null), 0, [], null);

    private sealed class StubStore(ListEntriesResult? result) : ICollectionEntryStore
    {
        public ListEntriesResult? Result { get; } = result;
        public int Calls { get; private set; }
        public Guid OwnerId { get; private set; }
        public Guid StoredCollectionId { get; private set; }
        public DateTime? AfterUtc { get; private set; }
        public Guid? AfterId { get; private set; }
        public int Limit { get; private set; }

        public Task<ListEntriesResult?> ListOwnedAsync(Guid ownerId, Guid collectionId, DateTime? afterUtc, Guid? afterIdExcluded, int limit, CancellationToken ct)
        {
            Calls++;
            OwnerId = ownerId;
            StoredCollectionId = collectionId;
            AfterUtc = afterUtc;
            AfterId = afterIdExcluded;
            Limit = limit;
            return Task.FromResult(Result);
        }

        public Task<EntryStatusChange?> SetStatusAsync(Guid ownerId, Guid collectionId, Guid entryId, byte to, DateTime nowUtc, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
