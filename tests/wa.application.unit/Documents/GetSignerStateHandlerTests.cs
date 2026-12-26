using System.Text;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Documents;
using wa.application.unit.Telemetry;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-031-04 (FR-031-4, AC-031-3, EC-031-1, EC-031-5): the signer turn-state read.</summary>
public class GetSignerStateHandlerTests
{
    private static readonly SignerLinkTokens Tokens = new(Encoding.UTF8.GetBytes("k"));
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private readonly RecordingLogger _logger = new();
    private readonly StubDocumentAuditStore _audit = new();
    private readonly StubDocumentSignerEmailStore _email = new();
    private readonly Document _doc = new() { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "NDA", LinkId = "abcd2345", Status = DocumentStatus.Sending };
    private readonly DocumentRecipient _first;
    private readonly DocumentRecipient _second;
    private readonly StubDocumentStore _store;
    private readonly StubSourceMinter _minter = new();

    public GetSignerStateHandlerTests()
    {
        _first = new() { Id = Guid.NewGuid(), DocumentId = _doc.Id, Address = "first@example.com", Order = 1 };
        _second = new() { Id = Guid.NewGuid(), DocumentId = _doc.Id, Address = "second@example.com", Order = 2 };
        _store = new StubDocumentStore { Found = new DocumentWithRecipients(_doc, [_first, _second]) };
    }

    private Task<SignerStateResult?> Run(DocumentRecipient r, string? linkId = "abcd2345", string? token = null)
    {
        var telemetry = new WaTelemetryReporter(_logger, new byte[32]);
        var handler = new GetSignerStateHandler(_store, _email, Tokens, new DocumentAuditRecorder(_audit, telemetry, new ManualTimeProvider(Now)), telemetry, _minter);
        return handler.Handle(new GetSignerStateQuery(linkId, token ?? Tokens.Create(r.Id), "203.0.113.7", "Mozilla/5.0"), CancellationToken.None);
    }

    [Fact]
    public async Task BadInputs_Null_NoViewRecorded()
    {
        Assert.Null(await Run(_first, linkId: "not-a-link"));
        Assert.Null(await Run(_first, token: new SignerLinkTokens(Encoding.UTF8.GetBytes("other")).Create(_first.Id)));
        Assert.Null(await Run(_first, linkId: "zzzzzzzz")); // well formed, no document
        Assert.Null(await Run(new DocumentRecipient { Id = Guid.NewGuid() })); // foreign recipient
        _doc.Status = DocumentStatus.Draft;
        Assert.Null(await Run(_first));
        Assert.Empty(_audit.ViewCalls);
        Assert.Empty(_minter.Calls);
    }

    [Fact]
    public async Task SecondSigner_WaitingForFirst() // AC-031-3
    {
        var r = await Run(_second);

        Assert.NotNull(r);
        Assert.Equal(SignerPageState.Waiting, r.State);
        Assert.Equal("first", r.WaitingFor);
        Assert.Null(r.SenderName);
        Assert.Equal("NDA", r.Title);
    }

    [Fact]
    public async Task FirstDeclined_SecondSignerSeesDeclined() // US-031-04
    {
        _first.Status = DocumentRecipientStatus.Declined;

        var r = await Run(_second);

        Assert.Equal(SignerPageState.Declined, r!.State);
    }

    [Fact]
    public async Task Voided_CarriesSenderName_FallsBackToLocalPart() // EC-031-5
    {
        _doc.Status = DocumentStatus.Voided;
        _email.Context = new DocumentSignerEmailContext("NDA", "abcd2345", DocumentStatus.Voided, "owner@example.com", " Doc User ", _doc.OwnerAppUserId, [_first, _second]);
        Assert.Equal("Doc User", (await Run(_first))!.SenderName);

        _email.Context = _email.Context with { OwnerDisplayName = "  " };
        Assert.Equal("owner", (await Run(_first))!.SenderName);
    }

    [Fact]
    public async Task Signed_CarriesSignedAt() // EC-031-1
    {
        var at = new DateTime(2026, 12, 24, 9, 30, 0, DateTimeKind.Utc);
        _first.Status = DocumentRecipientStatus.Signed;
        _first.SignedAtUtc = at;

        var r = await Run(_first);

        Assert.Equal(SignerPageState.Signed, r!.State);
        Assert.Equal(at, r.SignedAtUtc);
        Assert.Null(r.WaitingFor);
    }

    [Fact]
    public async Task Active_HasNoExtras_AndSkipsEmailStore()
    {
        var r = await Run(_first);

        Assert.Equal(SignerPageState.Active, r!.State);
        Assert.Null(r.WaitingFor);
        Assert.Null(r.SenderName);
        Assert.Null(r.SignedAtUtc);
        Assert.Equal(0, _email.Calls);
    }

    [Fact]
    public async Task Active_CarriesSourceReadLink() // T-031-01-02 AC-A
    {
        var r = await Run(_first);

        Assert.Equal(new Uri($"https://blob.example/documents/{_doc.Id:N}/source.pdf?sig=x"), r!.DocumentUrl);
        Assert.Equal([_doc.Id], _minter.Calls);
    }

    [Fact]
    public async Task NotActive_NoLink_AndNoMint() // T-031-01-02 AC-C
    {
        Assert.Null((await Run(_second))!.DocumentUrl); // waiting

        _first.Status = DocumentRecipientStatus.Declined;
        Assert.Null((await Run(_first))!.DocumentUrl); // declined
        _first.Status = DocumentRecipientStatus.Pending;

        _doc.Status = DocumentStatus.Voided;
        _email.Context = new DocumentSignerEmailContext("NDA", "abcd2345", DocumentStatus.Voided, "owner@example.com", "Doc User", _doc.OwnerAppUserId, [_first, _second]);
        Assert.Null((await Run(_first))!.DocumentUrl); // voided
        _doc.Status = DocumentStatus.Sending;

        _first.Status = DocumentRecipientStatus.Signed;
        _first.SignedAtUtc = new DateTime(2026, 12, 24, 9, 30, 0, DateTimeKind.Utc);
        Assert.Null((await Run(_first))!.DocumentUrl); // signed

        Assert.Empty(_minter.Calls);
    }

    [Fact]
    public async Task View_RecordedWithRecipient_AndTelemetryEmitted()
    {
        await Run(_first);

        var (entry, recipientId) = Assert.Single(_audit.ViewCalls);
        Assert.Equal(_first.Id, recipientId);
        Assert.Equal(_doc.Id, entry.DocumentId);
        Assert.NotNull(entry.IpHash);
        Assert.Contains(_logger.Entries, e => e.RenderedText == "sign_state_viewed active");
    }

    private sealed class StubSourceMinter : IDocumentSourceSasMinter
    {
        public List<Guid> Calls { get; } = [];

        public Uri MintDocumentSource(Guid documentId)
        {
            Calls.Add(documentId);
            return new Uri($"https://blob.example/documents/{documentId:N}/source.pdf?sig=x");
        }
    }
}
