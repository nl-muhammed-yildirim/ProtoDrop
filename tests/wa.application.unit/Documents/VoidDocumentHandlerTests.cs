using wa.application.Telemetry;
using wa.application.unit.Albums;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-030-04 (FR-030-7, AC-030-4, AC-032-4, EC-030-4): the void use case.</summary>
public class VoidDocumentHandlerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid DocId = Guid.NewGuid();
    private static readonly Guid Owner = Guid.NewGuid();

    private readonly RecordingLogger _logger = new();
    private readonly AlbumEvents _events = new();
    private readonly StubDocumentStore _store = new();
    private readonly StubDocumentSignerEmailStore _docs = new();

    public VoidDocumentHandlerTests() => _docs.Context = Context(DocumentStatus.Signed, DocumentRecipientStatus.Signed, DocumentRecipientStatus.Pending);

    private static DocumentRecipient R(int order, byte status) => new() { Id = Guid.NewGuid(), DocumentId = DocId, Order = order, Address = $"s{order}@example.com", Status = status };

    private static DocumentSignerEmailContext Context(byte status, byte first, byte second) =>
        new("NDA", "abcd2345", status, "owner@example.com", "Doc User", Owner, [R(1, first), R(2, second)]);

    private Task<VoidDocumentResult?> Run(string? id = null, Guid? user = null, bool pro = true)
    {
        var handler = new VoidDocumentHandler(_store, _docs, new StubSignPlan(pro), _events, new WaTelemetryReporter(_logger, new byte[32]), new ManualTimeProvider(Now));
        return handler.Handle(new VoidDocumentCommand(user ?? Owner, id ?? DocId.ToString("n")), CancellationToken.None);
    }

    [Fact]
    public async Task SignerTwoPending_Voids_AuditActorIsSender_EventAndTelemetryOnce() // AC-030-4, AC-032-4
    {
        var r = await Run();

        Assert.NotNull(r);
        Assert.True(r.Created);
        var attempt = Assert.Single(_store.VoidAttempts);
        Assert.Equal(AuditEntryType.Voided, attempt.Audit.Type);
        Assert.Equal("owner@example.com", attempt.Audit.ActorEmail);
        Assert.Equal(Now.UtcDateTime, attempt.Audit.AtUtc);
        var published = Assert.Single(_events.Published);
        Assert.Equal(EventType.DocumentVoided, published.Type);
        Assert.Equal(DocId.ToString("n"), published.PartitionKey);
        Assert.Single(_logger.Entries, e => e.RenderedText == $"document_voided {DocId:n}");
    }

    [Fact]
    public async Task AlreadyVoided_ReturnsNotCreated_NoStoreCall_NoEvent()
    {
        _docs.Context = Context(DocumentStatus.Voided, DocumentRecipientStatus.Signed, DocumentRecipientStatus.Pending);

        var r = await Run();

        Assert.NotNull(r);
        Assert.False(r.Created);
        Assert.Empty(_store.VoidAttempts);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Completed_Throws409_NothingStored() // EC-030-4
    {
        _docs.Context = Context(DocumentStatus.Completed, DocumentRecipientStatus.Signed, DocumentRecipientStatus.Signed);

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run());

        Assert.Empty(_store.VoidAttempts);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task Declined_Throws409()
    {
        _docs.Context = Context(DocumentStatus.Sending, DocumentRecipientStatus.Declined, DocumentRecipientStatus.Pending);

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run());
        Assert.Empty(_store.VoidAttempts);
    }

    [Fact]
    public async Task StoreStateChanged_Throws409_NoEvent() // the race: the last signer won
    {
        _store.NextVoid = VoidOutcome.StateChanged;

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run());

        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task StoreAlreadyVoided_NotCreated_NoEvent()
    {
        _store.NextVoid = VoidOutcome.AlreadyVoided;

        var r = await Run();

        Assert.NotNull(r);
        Assert.False(r.Created);
        Assert.Empty(_events.Published);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task ForeignOwner_ReturnsNull()
    {
        Assert.Null(await Run(user: Guid.NewGuid()));
        Assert.Empty(_store.VoidAttempts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("nope")]
    public async Task BadId_ReturnsNull(string? id)
    {
        var handler = new VoidDocumentHandler(_store, _docs, new StubSignPlan(true), _events, new WaTelemetryReporter(_logger, new byte[32]), new ManualTimeProvider(Now));

        Assert.Null(await handler.Handle(new VoidDocumentCommand(Owner, id), CancellationToken.None));
        Assert.Equal(0, _docs.Calls);
    }

    [Fact]
    public async Task UnknownId_ReturnsNull()
    {
        _docs.Context = null;

        Assert.Null(await Run());
    }

    [Fact]
    public async Task FreePlan_ThrowsForbidden_BeforeAnyRead()
    {
        await Assert.ThrowsAsync<DocumentForbiddenException>(() => Run(pro: false));

        Assert.Equal(0, _docs.Calls);
    }
}
