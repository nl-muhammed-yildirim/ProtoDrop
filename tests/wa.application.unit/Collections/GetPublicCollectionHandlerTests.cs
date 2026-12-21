using wa.application.UseCases.Collections;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>US-025-01 (AC-025-1 public read): known, unknown and malformed links.</summary>
public class GetPublicCollectionHandlerTests
{
    [Fact]
    public async Task KnownLink_ReturnsTitleAndDescription()
    {
        var store = new StubStore(new Collection { Title = "Client onboarding", Description = "Send your ID.", LinkId = "abcd2345", RequireName = false, RequireEmail = true, RequireFiles = true });

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal("Client onboarding", r.Title);
        Assert.Equal("Send your ID.", r.Description);
        Assert.False(r.RequireName);
        Assert.True(r.RequireEmail);
        Assert.True(r.RequireFiles);
    }

    [Fact]
    public async Task KnownLink_ReturnsStatusAndDue() // US-025-04
    {
        var due = new DateTime(2026, 12, 5, 22, 59, 59, 999, DateTimeKind.Utc);
        var store = new StubStore(new Collection { Title = "T", LinkId = "abcd2345", Status = CollectionStatus.PastDue, DueAtUtc = due });

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal(CollectionStatus.PastDue, r.Status);
        Assert.Equal(due, r.DueAtUtc);
    }

    [Fact]
    public async Task KnownLink_ReturnsOwnerLimits() // US-026-01 (FR-026-4): the contributor client checks against the owner's plan
    {
        var store = new StubStore(new Collection { Title = "T", LinkId = "abcd2345", OwnerAppUserId = Guid.NewGuid() });

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal(1000, r.MaxTransferSize);
        Assert.Equal(400, r.MaxSingleFile);
    }

    [Fact]
    public async Task KnownLink_ReturnsCollectorName() // US-068-03 (AC-068-3.1)
    {
        var store = new StubStore(new Collection { Title = "T", LinkId = "abcd2345" });

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.NotNull(r);
        Assert.Equal("Ana", r.CollectorName);
    }

    [Fact]
    public async Task Full_FalseBelowCap_TrueAtCap() // D-37
    {
        var store = new StubStore(new Collection { Title = "T", LinkId = "abcd2345" }) { EntryCount = Collection.MaxEntries - 1 };
        var handler = new GetPublicCollectionHandler(store, new StubOwnerLimits());

        var below = await handler.Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);
        store.EntryCount = Collection.MaxEntries;
        var atCap = await handler.Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.False(below!.Full);
        Assert.True(atCap!.Full);
    }

    [Fact]
    public async Task NoCollectorName_StillReturnsTheCollection() // US-068-03 (AC-068-3.3)
    {
        var store = new StubStore(new Collection { Title = "Client onboarding", LinkId = "abcd2345" }, collectorName: null);

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.NotNull(r);
        Assert.Null(r.CollectorName);
        Assert.Equal("Client onboarding", r.Title);
    }

    [Fact]
    public async Task UnknownWellFormedLink_ReturnsNull()
    {
        var store = new StubStore(null);

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery("abcd2345"), CancellationToken.None);

        Assert.Null(r);
        Assert.Equal(1, store.Calls);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("ABCDEFGH")]
    [InlineData("abcdefgi")] // 'i' is outside the charset
    [InlineData("abcdefghj")]
    [InlineData("")]
    public async Task MalformedLink_ReturnsNull_WithoutStoreCall(string linkId)
    {
        var store = new StubStore(new Collection { Title = "x", LinkId = linkId });

        var r = await new GetPublicCollectionHandler(store, new StubOwnerLimits()).Handle(new GetPublicCollectionQuery(linkId), CancellationToken.None);

        Assert.Null(r);
        Assert.Equal(0, store.Calls);
    }

    private sealed class StubOwnerLimits : IOwnerPlanLimits
    {
        public Task<LimitsRecord> ForOwnerAsync(Guid ownerAppUserId, CancellationToken ct) =>
            Task.FromResult(new LimitsRecord { MaxTransferSize = 1000, MaxSingleFile = 400 });
    }

    private sealed class StubStore(Collection? found, string? collectorName = "Ana") : ISubmissionStore
    {
        public int Calls { get; private set; }

        public Task<SubmissionTarget?> FindTargetAsync(string linkId, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(found is null ? null : new SubmissionTarget(found, collectorName));
        }

        public int EntryCount { get; set; }

        public Task<int> CountEntriesAsync(Guid collectionId, CancellationToken ct) => Task.FromResult(EntryCount);

        public Task<bool> SaveEntryAsync(CollectionEntry entry, IReadOnlyList<BlobRef> blobRefs, IReadOnlyList<FileItem> fileItems, int maxEntries, CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
