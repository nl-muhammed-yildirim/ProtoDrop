using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;
using wa.application.Blob;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Documents;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.infrastructure.Documents;
using Xunit;

namespace wa.workers.unit.Documents;

/// <summary>US-033-01 (AC-033-1, EC-033-1, EC-033-4): the f-zip final-document trigger — route contract, auth, 404, reuse, merge, failure paths.</summary>
public class DocumentFinalFunctionTests
{
    private const string Sign = "test-sign-key";
    private const string SourcePath = "documents/x/source.pdf";
    private const string SigPath = "documents/x/signatures/a.png";
    private static readonly Guid Id = Guid.NewGuid();

    private readonly InMemoryBlobStore _store = new();
    private readonly Events _events = new();
    private readonly TelemetryLog _log = new();
    private DocumentFinalContext? _context;
    private readonly DocumentFinalFunction _fn;

    public DocumentFinalFunctionTests()
    {
        _context = Completed();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wa:Zip:SignKey"] = Sign }).Build();
        _fn = new DocumentFinalFunction(_store, _store, new Source(() => _context), new PdfSharpFinalPdfComposer(), _events,
            new WaTelemetryReporter(_log, [0]), TimeProvider.System, config, NullLogger<DocumentFinalFunction>.Instance);
        _store.Blobs[SourcePath] = DocumentFinalTestData.Pdf(2);
        _store.Blobs[SigPath] = DocumentFinalTestData.Png;
    }

    private static DocumentFinalContext Completed() =>
        new(Guid.NewGuid(), DocumentStatus.Completed, SourcePath, [new FinalSigner(1, SigPath, 1, new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc))]);

    private static HttpTriggerAttribute Trigger() =>
        typeof(DocumentFinalFunction).GetMethod(nameof(DocumentFinalFunction.Run))!.GetParameters()
            .Select(p => p.GetCustomAttribute<HttpTriggerAttribute>()).Single(a => a is not null)!;

    [Fact]
    public void Run_TriggerRoute_EqualsSharedContract_AndPlaceholdersMatchParameters()
    {
        Assert.Equal(ZipHandOff.DocumentFinalRoute, Trigger().Route);
        var names = typeof(DocumentFinalFunction).GetMethod(nameof(DocumentFinalFunction.Run))!.GetParameters().Select(p => p.Name).ToList();
        var placeholders = Regex.Matches(Trigger().Route!, @"\{(\w+)(:[^}]*)?\}").Select(m => m.Groups[1].Value).ToList();

        Assert.Single(placeholders);
        Assert.All(placeholders, n => Assert.Contains(n, names, StringComparer.Ordinal));
        Assert.Equal("post", Assert.Single(Trigger().Methods!), ignoreCase: true);
    }

    [Fact]
    public async Task BadSign_401()
    {
        var r = await _fn.Run(null!, new TestHttpRequest("wrong"), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task UnknownDocument_404()
    {
        _context = null;

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Voided_404_NoFinal() // EC-033-4
    {
        _context = Completed() with { Status = DocumentStatus.Voided };

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.False(_store.Blobs.ContainsKey(BlobPaths.DocumentFinal(Id)));
    }

    [Fact]
    public async Task HappyPath_UploadsFinal_PublishesCompleted_LogsTelemetry() // AC-033-1
    {
        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var doc = DocumentFinalTestData.Open(_store.Blobs[BlobPaths.DocumentFinal(Id)]);
        Assert.Equal(2, doc.PageCount);
        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.DocumentCompleted, e.Type);
        Assert.Equal(Id.ToString("n"), e.PartitionKey);
        Assert.Contains(BlobPaths.DocumentFinal(Id), System.Text.Json.JsonSerializer.Serialize(e.Payload));
        Assert.Contains(_log.Messages, m => m.StartsWith($"document_final_generated {Id:n}", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwoSignatureRows_BurnExactlyTwoSignaturesAndTwoStamps() // US-033-03 AC 1, FR-033-2
    {
        const string SigPath2 = "documents/x/signatures/b.png";
        var at1 = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var at2 = new DateTime(2026, 12, 26, 11, 30, 0, DateTimeKind.Utc);
        _context = Completed() with { Signers = [new FinalSigner(1, SigPath, 1, at1), new FinalSigner(2, SigPath2, 1, at2)] };
        _store.Blobs[SigPath2] = DocumentFinalTestData.RedPng; // differs: PDFsharp de-duplicates identical images

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        using var doc = DocumentFinalTestData.Open(_store.Blobs[BlobPaths.DocumentFinal(Id)]);
        var xobjects = doc.Pages[0].Resources.Elements.GetDictionary("/XObject")!;
        Assert.Equal(2, xobjects.Elements.Count);
        var content = string.Concat(doc.Pages[0].Contents.Elements.Items.Select(i => System.Text.Encoding.Latin1.GetString(((PdfSharp.Pdf.Advanced.PdfContent)((PdfSharp.Pdf.Advanced.PdfReference)i).Value).Stream.UnfilteredValue)));
        Assert.Contains($"({FinalDocumentLayout.FormatStamp(at1)}) Tj", content);
        Assert.Contains($"({FinalDocumentLayout.FormatStamp(at2)}) Tj", content);
        Assert.Equal(2, Regex.Matches(content, @"\bTj\b|\bTJ\b").Count);
    }

    [Fact]
    public async Task HappyPath_SourceUntouched_CompletedCarriesExactFinalPath() // US-033-03: never alias
    {
        var before = _store.Blobs[SourcePath].ToArray();

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.True(before.SequenceEqual(_store.Blobs[SourcePath]));
        var e = Assert.Single(_events.Published);
        var payload = System.Text.Json.JsonSerializer.SerializeToElement(e.Payload);
        Assert.Equal(BlobPaths.DocumentFinal(Id), payload.GetProperty("finalBlobPath").GetString());
    }

    [Fact]
    public void SourceFinalMarkerSignaturePaths_NeverAlias() // TA-3.5
    {
        var paths = new HashSet<string>
        {
            BlobPaths.DocumentSource(Id),
            BlobPaths.DocumentFinal(Id),
            BlobPaths.DocumentFinalFailedMarker(Id),
            BlobPaths.DocumentSignature(Id, Guid.NewGuid())
        };

        Assert.Equal(4, paths.Count);
    }

    [Fact]
    public async Task FinalExists_200_NoUploadNoEvent()
    {
        _store.Blobs[BlobPaths.DocumentFinal(Id)] = [1];

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Empty(_store.Uploads);
        Assert.Empty(_events.Published);
    }

    [Fact]
    public async Task SecondRun_AfterSuccess_PublishesNoSecondCompleted() // finding 2: at-most-once document.completed
    {
        await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task LostRace_FinalCreatedByOtherRun_NoOverwrite_NoSecondCompleted()
    {
        // The other run creates final.pdf between this run's exists check and its upload.
        _store.OnBeforeTryUpload = path => _store.Blobs[path] = [9, 9, 9];

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(new byte[] { 9, 9, 9 }, _store.Blobs[BlobPaths.DocumentFinal(Id)]);
        Assert.Empty(_events.Published);
        Assert.Empty(_store.Deletes);
    }

    [Fact]
    public async Task RepeatedMissingSignature_PublishesFinalFailedOnce()
    {
        _store.Blobs.Remove(SigPath);

        await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));
        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Single(_events.Published);
    }

    [Fact]
    public async Task MissingSignature_500_PublishesFinalFailed_NoFinal() // EC-033-1
    {
        _store.Blobs.Remove(SigPath);

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.DocumentFinalFailed, e.Type);
        Assert.Contains(DocumentFinalFailure.SigMissing, System.Text.Json.JsonSerializer.Serialize(e.Payload));
        Assert.False(_store.Blobs.ContainsKey(BlobPaths.DocumentFinal(Id)));
    }

    [Fact]
    public async Task WebpSignature_500_SigUnreadable()
    {
        _store.Blobs[SigPath] = DocumentFinalTestData.NotAnImage;

        var r = await _fn.Run(null!, new TestHttpRequest(Sign), Id.ToString("n"));

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        var e = Assert.Single(_events.Published);
        Assert.Equal(EventType.DocumentFinalFailed, e.Type);
        Assert.Contains(DocumentFinalFailure.SigUnreadable, System.Text.Json.JsonSerializer.Serialize(e.Payload));
        Assert.False(_store.Blobs.ContainsKey(BlobPaths.DocumentFinal(Id)));
    }

    private sealed class Source(Func<DocumentFinalContext?> get) : IDocumentFinalSource
    {
        public Task<DocumentFinalContext?> GetAsync(Guid documentId, CancellationToken ct) => Task.FromResult(get());
    }

    private sealed class Events : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }

    private sealed class TelemetryLog : ILogger<WaTelemetryReporter>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Messages.Add(formatter(state, exception));
    }
}

/// <summary>Shared fixtures for the US-033-01 tests: a blank PDF and a 1x1 PNG.</summary>
internal static class DocumentFinalTestData
{
    public static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    /// <summary>A second, different 1x1 PNG — PDFsharp stores identical image bytes once, so two signers need distinct images to get two XObjects.</summary>
    public static readonly byte[] RedPng = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4z8AAAAMBAQDJ/pLvAAAAAElFTkSuQmCC");

    /// <summary>A baseline 1x1 JPEG.</summary>
    public static readonly byte[] Jpeg = Convert.FromBase64String("/9j/4AAQSkZJRgABAQEAYABgAAD/2wBDAAMCAgMCAgMDAwMEAwMEBQgFBQQEBQoHBwYIDAoMDAsKCwsNDhIQDQ4RDgsLEBYQERMUFRUVDA8XGBYUGBIUFRT/2wBDAQMEBAUEBQkFBQkUDQsNFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBQUFBT/wAARCAABAAEDASIAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwD8qqKKKAP/2Q==");

    public static readonly byte[] NotAnImage = [0x52, 0x49, 0x46, 0x46, 0x00, 0x00, 0x00, 0x00, 0x57, 0x45, 0x42, 0x50]; // RIFF....WEBP

    public static byte[] Pdf(int pages)
    {
        using var doc = new PdfDocument();
        for (var i = 0; i < pages; i++) doc.AddPage();
        using var ms = new MemoryStream();
        doc.Save(ms, false);
        return ms.ToArray();
    }

    public static PdfDocument Open(byte[] bytes) => PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Import);
}
