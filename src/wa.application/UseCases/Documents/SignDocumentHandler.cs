using MediatR;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.UseCases.Auth;
using wa.domain;
using wa.domain.Analytics;
using wa.domain.ValueObjects;

namespace wa.application.UseCases.Documents;

/// <summary>
/// US-031-01 (FR-031-1..3, AC-031-1/2/4, EC-031-1/3/5): stores one signature. Order: link and token gates (null = 404), state gate
/// (signed = idempotent success, other non-active = <see cref="SignStateChangedException"/>), method, bounded body read, content sniff,
/// then one store transaction that also writes the blob. The server clock is the only time source (FR-031-3).
/// </summary>
/// <param name="store">Document persistence port.</param>
/// <param name="tokens">Signer link token reader.</param>
/// <param name="writer">Blob writer for the image.</param>
/// <param name="events">Publishes <c>document.signed</c>.</param>
/// <param name="telemetry">Telemetry exit and the keyed IP hash.</param>
/// <param name="time">Clock source.</param>
/// <param name="finalTrigger">US-033-01: starts final-PDF generation when this sign completes the document.</param>
public sealed class SignDocumentHandler(
    IDocumentStore store,
    SignerLinkTokens tokens,
    IBlobContentWriter writer,
    IEventPublisher events,
    WaTelemetryReporter telemetry,
    TimeProvider time,
    IDocumentFinalTrigger finalTrigger) : IRequestHandler<SignDocumentCommand, SignDocumentResult?>
{
    private const int ReadChunk = 81920;
    private const int SniffBytes = 1024;

    private readonly IDocumentStore _store = store;
    private readonly SignerLinkTokens _tokens = tokens;
    private readonly IBlobContentWriter _writer = writer;
    private readonly IEventPublisher _events = events;
    private readonly WaTelemetryReporter _telemetry = telemetry;
    private readonly TimeProvider _time = time;
    private readonly IDocumentFinalTrigger _finalTrigger = finalTrigger;

    /// <inheritdoc />
    /// <exception cref="SignStateChangedException">The signer's state is not active.</exception>
    /// <exception cref="DocumentValidationException">The method or image is invalid.</exception>
    /// <exception cref="SignatureTooLargeException">The image is over the 1 MB cap.</exception>
    public async Task<SignDocumentResult?> Handle(SignDocumentCommand request, CancellationToken cancellationToken)
    {
        if (!LinkId.IsWellFormed(request.LinkId)) return null;
        if (_tokens.Read(request.Token) is not { } recipientId) return null;

        var found = await _store.FindByLinkIdAsync(request.LinkId!, cancellationToken);
        if (found is null) return null;
        if (SignerPageStates.Resolve(found.Document.Status, found.Recipients, recipientId) is not { } state) return null;

        var document = found.Document;
        var recipient = found.Recipients.First(r => r.Id == recipientId);
        if (state == SignerPageState.Signed)
            return new SignDocumentResult(document.LinkId, document.Title, recipient.SignedAtUtc ?? default, false);
        if (state != SignerPageState.Active)
            throw new SignStateChangedException();

        if (!SignMethod.TryParse(request.Method, out var method))
            throw DocumentValidationException.ForField("method", "Choose draw, type or upload.");

        var (buffer, length) = await ReadBoundedAsync(request.Content, Signature.MaxImageBytes, cancellationToken);
        if (length > Signature.MaxImageBytes) throw new SignatureTooLargeException();
        if (length == 0) throw DocumentValidationException.ForField("image", "Add a signature image.");

        var type = LogoContentSniffer.Sniff(buffer.AsSpan(0, Math.Min(length, SniffBytes)));
        var allowed = method == SignMethod.Upload
            ? type is LogoImageType.Png or LogoImageType.Jpeg or LogoImageType.WebP
            : type is LogoImageType.Png;
        if (!allowed) throw DocumentValidationException.ForField("image", "Use a PNG, JPEG or WebP image.");
        var contentType = LogoContentSniffer.ContentTypeOf(type!.Value);

        var now = _time.GetUtcNow().UtcDateTime;
        var path = BlobPaths.DocumentSignature(document.Id, recipient.Id);
        var blob = new BlobRef { Id = Guid.NewGuid(), BlobPath = path, SizeBytes = length, RefCount = 1, CreatedAtUtc = now };
        var row = new Signature { Id = Guid.NewGuid(), DocumentRecipientId = recipient.Id, Method = method, SigBlobRefId = blob.Id, PageNumber = 1, SignedAtUtc = now };
        var audit = AuditEntry.Signed(
            document.Id,
            recipient.Id,
            recipient.Address,
            string.IsNullOrEmpty(request.ClientIp) ? null : _telemetry.IpSlot(request.ClientIp),
            BrowserFamily.FromUserAgent(request.UserAgent),
            now);
        var attempt = new SignAttempt(document.Id, recipient.Id, row, blob, audit, now);

        var outcome = await _store.TrySignAsync(attempt, async ct =>
        {
            using var content = new MemoryStream(buffer, 0, length, writable: false);
            await _writer.UploadAsync(path, content, contentType, ct);
        }, cancellationToken);

        switch (outcome.Kind)
        {
            case SignOutcomeKind.StateChanged:
                throw new SignStateChangedException();
            case SignOutcomeKind.AlreadySigned:
                return new SignDocumentResult(document.LinkId, document.Title, outcome.SignedAtUtc ?? now, false);
        }

        await _events.PublishAsync(new EventEnvelope
        {
            EventId = Guid.NewGuid(),
            Type = EventType.DocumentSigned,
            Version = 1,
            OccurredAtUtc = now,
            CorrelationId = AlbumCorrelation.Current(),
            PartitionKey = document.Id.ToString("n"),
            Payload = new { documentId = document.Id, recipientId = recipient.Id }
        }, cancellationToken);
        _telemetry.SignatureCreated(document.Id, method);
        if (outcome.Completed) _finalTrigger.Fire(document.Id);

        return new SignDocumentResult(document.LinkId, document.Title, outcome.SignedAtUtc ?? now, true);
    }

    /// <summary>Reads at most limit + 1 bytes: an oversize body is detected without buffering it.</summary>
    private static async Task<(byte[] Buffer, int Length)> ReadBoundedAsync(Stream source, long limit, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var chunk = new byte[ReadChunk];
        while (ms.Length <= limit)
        {
            var want = (int)Math.Min(chunk.Length, limit + 1 - ms.Length);
            var read = await source.ReadAsync(chunk.AsMemory(0, want), ct);
            if (read == 0)
                break;
            ms.Write(chunk, 0, read);
        }

        return (ms.GetBuffer(), (int)ms.Length);
    }
}
