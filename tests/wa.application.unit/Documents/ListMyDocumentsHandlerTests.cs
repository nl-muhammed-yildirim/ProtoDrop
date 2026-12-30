using wa.application.UseCases.Documents;
using wa.domain.Transfers;

namespace wa.application.unit.Documents;

/// <summary>T-030-01-02: My documents keyset paging (TA-4.1.4).</summary>
public class ListMyDocumentsHandlerTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    [Fact]
    public async Task MoreRowsThanLimit_ReturnsLimit_AndNextCursorOfLastReturned()
    {
        var rows = Rows(3);
        var store = new StubDocumentStore();
        store.OwnedRows.AddRange(rows);

        var result = await new ListMyDocumentsHandler(store).Handle(new ListMyDocumentsQuery(Owner, null, 2), CancellationToken.None);

        Assert.Equal(3, store.LastTake); // limit + 1
        Assert.Equal(2, result.Items.Count);
        Assert.Equal(CursorCodec.Encode(rows[1].CreatedAtUtc, rows[1].Id), result.NextCursor);
    }

    [Fact]
    public async Task LastPage_NextCursorNull()
    {
        var store = new StubDocumentStore();
        store.OwnedRows.AddRange(Rows(2));

        var result = await new ListMyDocumentsHandler(store).Handle(new ListMyDocumentsQuery(Owner, null, 2), CancellationToken.None);

        Assert.Equal(2, result.Items.Count);
        Assert.Null(result.NextCursor);
    }

    [Fact]
    public async Task Cursor_IsDecodedAndPassedToStore()
    {
        var at = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
        var id = Guid.NewGuid();
        var store = new StubDocumentStore();

        await new ListMyDocumentsHandler(store).Handle(new ListMyDocumentsQuery(Owner, CursorCodec.Encode(at, id), 25), CancellationToken.None);

        Assert.Equal(at, store.LastAfterUtc);
        Assert.Equal(id, store.LastAfterId);
    }

    [Fact]
    public async Task MalformedCursor_Throws_StoreNotCalled()
    {
        var store = new StubDocumentStore();

        await Assert.ThrowsAsync<CursorFormatException>(() =>
            new ListMyDocumentsHandler(store).Handle(new ListMyDocumentsQuery(Owner, "%%%", 25), CancellationToken.None));

        Assert.Equal(0, store.ListCalls);
    }

    [Fact]
    public async Task CountsAndOwner_PassedThrough()
    {
        var store = new StubDocumentStore();
        store.OwnedRows.Add(new MyDocumentRow(Guid.NewGuid(), "abcd2345", "NDA", 1, 1, 2, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc)));

        var result = await new ListMyDocumentsHandler(store).Handle(new ListMyDocumentsQuery(Owner, null, 25), CancellationToken.None);

        Assert.Equal(Owner, store.LastOwnerId);
        Assert.Equal((1, 2), (result.Items[0].SignedCount, result.Items[0].SignerCount));
    }

    private static List<MyDocumentRow> Rows(int n) =>
        Enumerable.Range(0, n)
            .Select(i => new MyDocumentRow(Guid.NewGuid(), $"abcd234{i}", $"Doc {i}", 1, 0, 1, new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(-i)))
            .ToList();
}
