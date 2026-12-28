using System.Text;
using wa.application.Blob;
using wa.application.Telemetry;
using wa.application.unit.Albums;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-031-01 (FR-031-1..3, AC-031-1/2/4, EC-031-1/3/5): the sign use case.</summary>
public class SignDocumentHandlerTests
{
    private static readonly SignerLinkTokens Tokens = new(Encoding.UTF8.GetBytes("k"));
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly byte[] PngHead = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] JpegHead = [0xFF, 0xD8, 0xFF, 0xE0];
    private static readonly byte[] WebPHead = [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50]; // RIFF....WEBP

    private readonly RecordingLogger _logger = new();
    private readonly StubContentWriter _writer = new();
    private readonly AlbumEvents _events = new();
    private readonly Document _doc = new() { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "NDA", LinkId = "abcd2345", Status = DocumentStatus.Sending };
    private readonly DocumentRecipient _first;
    private readonly DocumentRecipient _second;
    private readonly StubDocumentStore _store;
    private readonly RecordingFinalTrigger _finalTrigger = new();

    public SignDocumentHandlerTests()
    {
        _first = new() { Id = Guid.NewGuid(), DocumentId = _doc.Id, Address = "first@example.com", Order = 1 };
        _second = new() { Id = Guid.NewGuid(), DocumentId = _doc.Id, Address = "second@example.com", Order = 2 };
        _store = new StubDocumentStore { Found = new DocumentWithRecipients(_doc, [_first, _second]) };
    }

    private static byte[] Image(byte[] head, int length)
    {
        var bytes = new byte[length];
        head.CopyTo(bytes, 0);
        return bytes;
    }

    private Task<SignDocumentResult?> Run(DocumentRecipient r, string? method, byte[] body, string? linkId = "abcd2345", string? token = null)
    {
        var handler = new SignDocumentHandler(_store, Tokens, _writer, _events, new WaTelemetryReporter(_logger, new byte[32]), new ManualTimeProvider(Now), _finalTrigger);
        return handler.Handle(new SignDocumentCommand(linkId, token ?? Tokens.Create(r.Id), method, new MemoryStream(body), "203.0.113.7", "Mozilla/5.0"), CancellationToken.None);
    }

    [Fact]
    public async Task Draw_Png_StoresAttemptBlobEventAndTelemetry() // AC-031-1
    {
        var r = await Run(_first, "draw", Image(PngHead, 64));

        Assert.NotNull(r);
        Assert.True(r.Created);
        Assert.Equal(Now.UtcDateTime, r.SignedAtUtc);
        var attempt = Assert.Single(_store.SignAttempts);
        Assert.Equal(SignMethod.Draw, attempt.Signature.Method);
        Assert.Equal(1, attempt.Signature.PageNumber);
        Assert.Equal(Now.UtcDateTime, attempt.Signature.SignedAtUtc);
        Assert.Equal(Now.UtcDateTime, attempt.Audit.AtUtc);
        Assert.Equal(AuditEntryType.Signed, attempt.Audit.Type);
        Assert.Equal(attempt.Blob.Id, attempt.Signature.SigBlobRefId);
        var written = Assert.Single(_writer.Written);
        Assert.Equal(BlobPaths.DocumentSignature(_doc.Id, _first.Id), written.Path);
        Assert.Equal("image/png", written.ContentType);
        var published = Assert.Single(_events.Published);
        Assert.Equal(EventType.DocumentSigned, published.Type);
        Assert.Contains(_logger.Entries, e => e.RenderedText == $"signature_created {_doc.Id:n} draw");
    }

    [Fact]
    public async Task LastSigner_Completed_FiresFinalTrigger() // AC-033-1
    {
        _store.NextSign = new SignOutcome(SignOutcomeKind.Signed, null, Completed: true);

        await Run(_first, "draw", Image(PngHead, 64));

        Assert.Equal(_doc.Id, Assert.Single(_finalTrigger.Fired));
    }

    [Fact]
    public async Task NotLast_DoesNotFire()
    {
        await Run(_first, "draw", Image(PngHead, 64));

        Assert.Empty(_finalTrigger.Fired);
    }

    [Fact]
    public async Task AlreadySigned_DoesNotFire()
    {
        _store.NextSign = new SignOutcome(SignOutcomeKind.AlreadySigned, Now.UtcDateTime, Completed: true);

        await Run(_first, "draw", Image(PngHead, 64));

        Assert.Empty(_finalTrigger.Fired);
    }

    [Fact]
    public async Task Type_Png_StoresPngWithMethodType() // AC-031-2
    {
        await Run(_first, "type", Image(PngHead, 64));

        Assert.Equal(SignMethod.Type, Assert.Single(_store.SignAttempts).Signature.Method);
        Assert.Equal("image/png", Assert.Single(_writer.Written).ContentType);
    }

    [Fact]
    public async Task Upload_Jpeg_StoresWithJpegContentType()
    {
        await Run(_first, "upload", Image(JpegHead, 64));

        Assert.Equal(SignMethod.Upload, Assert.Single(_store.SignAttempts).Signature.Method);
        Assert.Equal("image/jpeg", Assert.Single(_writer.Written).ContentType);
    }

    [Fact]
    public async Task Upload_WebP_ThrowsValidation_NothingStored()
    {
        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => Run(_first, "upload", Image(WebPHead, 64)));

        Assert.Equal("image", ex.Field);
        Assert.Equal("Use a PNG or JPEG image.", ex.Message);
        Assert.Empty(_writer.Written);
        Assert.Empty(_store.SignAttempts);
        Assert.Empty(_events.Published);
        Assert.Empty(_finalTrigger.Fired);
    }

    [Fact]
    public async Task OneMegabyte_Accepted_OnePlusOneByte_TooLargeBeforeAnyWrite() // EC-031-3
    {
        Assert.NotNull(await Run(_first, "upload", Image(PngHead, Signature.MaxImageBytes)));

        _writer.Written.Clear();
        _store.SignAttempts.Clear();
        await Assert.ThrowsAsync<SignatureTooLargeException>(() => Run(_first, "upload", Image(PngHead, Signature.MaxImageBytes + 1)));
        Assert.Empty(_writer.Written);
        Assert.Empty(_store.SignAttempts);
    }

    [Fact]
    public async Task InvalidInput_ThrowsValidation_NothingWritten()
    {
        var svg = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>");
        await Assert.ThrowsAsync<DocumentValidationException>(() => Run(_first, "upload", svg));
        await Assert.ThrowsAsync<DocumentValidationException>(() => Run(_first, "draw", Image(JpegHead, 64)));
        await Assert.ThrowsAsync<DocumentValidationException>(() => Run(_first, "draw", []));
        await Assert.ThrowsAsync<DocumentValidationException>(() => Run(_first, "pen", Image(PngHead, 64)));

        Assert.Empty(_writer.Written);
        Assert.Empty(_store.SignAttempts);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task AlreadySigned_IsIdempotent_NoWriteNoEventNoTelemetry() // EC-031-1, AC-031-4
    {
        _first.Status = DocumentRecipientStatus.Signed;
        _first.SignedAtUtc = Now.UtcDateTime.AddMinutes(-5);

        var r = await Run(_first, "draw", Image(PngHead, 64));

        Assert.NotNull(r);
        Assert.False(r.Created);
        Assert.Equal(_first.SignedAtUtc, r.SignedAtUtc);
        Assert.Empty(_store.SignAttempts);
        Assert.Empty(_writer.Written);
        Assert.Empty(_events.Published);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task WaitingVoidedOrDeclined_ThrowsStateChanged() // EC-031-5
    {
        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_second, "draw", Image(PngHead, 64))); // waiting

        _doc.Status = DocumentStatus.Voided;
        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_first, "draw", Image(PngHead, 64)));

        _doc.Status = DocumentStatus.Sending;
        _first.Status = DocumentRecipientStatus.Declined;
        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_second, "draw", Image(PngHead, 64)));

        Assert.Empty(_writer.Written);
    }

    [Fact]
    public async Task StoreStateChanged_Throws_NoEvent()
    {
        _store.NextSign = new SignOutcome(SignOutcomeKind.StateChanged, null);

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_first, "draw", Image(PngHead, 64)));

        Assert.Empty(_events.Published);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task StoreAlreadySigned_ReturnsStoredState_NoEvent()
    {
        var at = Now.UtcDateTime.AddSeconds(-2);
        _store.NextSign = new SignOutcome(SignOutcomeKind.AlreadySigned, at);

        var r = await Run(_first, "draw", Image(PngHead, 64));

        Assert.False(r!.Created);
        Assert.Equal(at, r.SignedAtUtc);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task BadLinkOrToken_ReturnsNull()
    {
        var img = Image(PngHead, 64);
        Assert.Null(await Run(_first, "draw", img, linkId: "not-a-link"));
        Assert.Null(await Run(_first, "draw", img, token: new SignerLinkTokens(Encoding.UTF8.GetBytes("other")).Create(_first.Id)));
        Assert.Null(await Run(_first, "draw", img, linkId: "zzzzzzzz"));
        Assert.Null(await Run(new DocumentRecipient { Id = Guid.NewGuid() }, "draw", img));
        Assert.Empty(_store.SignAttempts);
    }
}
