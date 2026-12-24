using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Telemetry;
using wa.application.unit.Albums;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Documents;
using wa.application.UseCases.Transfers;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.unit.Documents;

/// <summary>US-030-01: AC-030-1 (send + order + event), AC-030-5 (Free blocked), EC-030-1 (own email), EC-030-3 (duplicates), EC-030-5 (size), D-40 (PDF only).</summary>
public class CreateDocumentHandlerTests
{
    private static readonly byte[] Key = [1, 2, 3];
    private static readonly Guid Owner = Guid.NewGuid();
    private static readonly byte[] PdfBytes = "%PDF-1.7\n"u8.ToArray();

    private sealed class Fixture(bool sign = true, params bool[] existsAnswers)
    {
        public StubDocumentStore Store { get; } = new(existsAnswers);
        public StubBlobs Blobs { get; } = new();
        public AlbumEvents Events { get; } = new();
        public RecordingLogger Logger { get; } = new();
        public Guid DraftId { get; } = Guid.NewGuid();
        public FinalizeFile File { get; } = new() { FileId = Guid.NewGuid(), Name = "Contract.pdf", SizeBytes = 100, ContentType = "application/pdf" };
        public LimitsRecord Limits { get; } = StubSignPlan.DefaultLimits();

        public Fixture Staged(byte[]? content = null, long? actualSize = null)
        {
            Blobs.Seed(DraftId, File, actualSize ?? File.SizeBytes);
            Blobs.SeedContent(DraftId, File.FileId, content ?? PdfBytes);
            return this;
        }

        public CreateDocumentHandler Build() =>
            new(Store, new StubSignPlan(sign, Limits), Blobs, Events, new WaTelemetryReporter(Logger, Key), new FixedTime(AlbumWorld.Now), NullLogger<CreateDocumentHandler>.Instance);

        public Task<CreateDocumentResult> Run(string? title = "NDA", params string?[] signers) =>
            Build().Handle(new CreateDocumentCommand(Owner, DraftId, [File], title, signers.Length == 0 ? ["a@example.com", "b@example.com"] : signers), CancellationToken.None);
    }

    [Fact]
    public async Task TwoSigners_StoredInOrder_StatusSending_BlobCopied_EventPublished() // AC-030-1
    {
        var f = new Fixture().Staged();

        var result = await f.Run();

        var (doc, blob, recipients) = Assert.Single(f.Store.Added);
        Assert.Equal(Owner, doc.OwnerAppUserId);
        Assert.Equal("NDA", doc.Title);
        Assert.Equal(DocumentStatus.Sending, doc.Status);
        Assert.Equal(AlbumWorld.Now.UtcDateTime, doc.CreatedAtUtc);
        Assert.True(LinkId.IsWellFormed(doc.LinkId));
        Assert.Null(doc.PdfBlobRefId);
        Assert.Null(doc.SequenceIndex);
        Assert.Equal(blob.Id, doc.SourceBlobRefId);
        Assert.Equal($"documents/{doc.Id:N}/source.pdf", blob.BlobPath);
        Assert.Equal(100, blob.SizeBytes);
        Assert.Equal([1, 2], recipients.Select(r => r.Order));
        Assert.Equal(["a@example.com", "b@example.com"], recipients.Select(r => r.Address));
        Assert.All(recipients, r => Assert.Equal(DocumentRecipientStatus.Pending, r.Status));
        Assert.Equal([blob.BlobPath], f.Blobs.Copied);
        Assert.Equal(doc.Id, result.Id);
        Assert.Equal(2, result.SignerCount);

        var envelope = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.DocumentCreated, envelope.Type);
        Assert.Equal(doc.Id.ToString("n"), envelope.PartitionKey);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(2, json.RootElement.GetProperty("signerCount").GetInt32());
        Assert.Equal(doc.Id, json.RootElement.GetProperty("documentId").GetGuid());
        Assert.Equal("document_sent", Assert.Single(f.Logger.Entries).RenderedText);
    }

    [Fact]
    public async Task Free_Forbidden_NothingCopiedOrStored() // AC-030-5
    {
        var f = new Fixture(sign: false).Staged();

        await Assert.ThrowsAsync<DocumentForbiddenException>(() => f.Run());

        Assert.Empty(f.Blobs.Copied);
        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task OwnersOwnEmail_Accepted() // EC-030-1
    {
        var f = new Fixture().Staged();

        await f.Run("NDA", "me@example.com");

        Assert.Equal("me@example.com", Assert.Single(Assert.Single(f.Store.Added).Recipients).Address);
    }

    [Fact]
    public async Task DuplicateEmails_KeptAsTwoRows() // EC-030-3
    {
        var f = new Fixture().Staged();

        await f.Run("NDA", "a@example.com", "a@example.com");

        Assert.Equal(2, Assert.Single(f.Store.Added).Recipients.Count);
    }

    [Fact]
    public async Task OverTransferLimit_TransferSizeExceeded() // EC-030-5
    {
        var f = new Fixture().Staged();
        f.File.SizeBytes = f.Limits.MaxTransferSize + 1;

        await Assert.ThrowsAsync<TransferSizeExceededException>(() => f.Run());

        Assert.Empty(f.Blobs.Copied);
    }

    [Fact]
    public async Task NotPdfContent_ValidationOnFile_NothingCopied() // D-40
    {
        var f = new Fixture().Staged("PK\u0003\u0004zip"u8.ToArray());

        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => f.Run());

        Assert.Equal("file", ex.Field);
        Assert.Empty(f.Blobs.Copied);
    }

    [Fact]
    public async Task TooShortContent_ValidationOnFile()
    {
        var f = new Fixture().Staged("%PD"u8.ToArray());

        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => f.Run());

        Assert.Equal("file", ex.Field);
    }

    [Fact]
    public async Task NotPdfName_ValidationOnFile()
    {
        var f = new Fixture().Staged();
        f.File.Name = "letter.docx";

        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => f.Run());

        Assert.Equal("file", ex.Field);
    }

    [Fact]
    public async Task SizeMismatch_CopyDeleted_NothingStored()
    {
        var f = new Fixture().Staged(actualSize: 99);

        await Assert.ThrowsAsync<BlobSizeMismatchException>(() => f.Run());

        Assert.Single(f.Blobs.Copied);
        Assert.Equal(f.Blobs.Copied, f.Blobs.Deleted);
        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task SaveFails_CopyDeleted()
    {
        var f = new Fixture().Staged();
        f.Store.ThrowOnAdd = true;

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run());

        Assert.Equal(f.Blobs.Copied, f.Blobs.Deleted);
        Assert.Empty(f.Events.Published);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptyTitle_ValidationOnTitle(string? title)
    {
        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => new Fixture().Staged().Run(title));

        Assert.Equal("title", ex.Field);
    }

    [Fact]
    public async Task TooLongTitle_ValidationOnTitle()
    {
        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => new Fixture().Staged().Run(new string('x', Document.TitleMaxLength + 1)));

        Assert.Equal("title", ex.Field);
    }

    [Fact]
    public async Task ZeroSigners_ValidationOnSigners()
    {
        var f = new Fixture().Staged();

        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => f.Run("NDA", "", "  "));

        Assert.Equal("signers", ex.Field);
    }

    [Fact]
    public async Task MoreThanMaxEmails_ValidationOnSigners()
    {
        var f = new Fixture().Staged();
        var many = Enumerable.Range(0, f.Limits.MaxEmails + 1).Select(i => $"s{i}@example.com").ToArray();

        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => f.Run("NDA", many));

        Assert.Equal("signers", ex.Field);
    }

    [Fact]
    public async Task BadEmail_ValidationOnSigners()
    {
        var f = new Fixture().Staged();

        var ex = await Assert.ThrowsAsync<DocumentValidationException>(() => f.Run("NDA", "nope"));

        Assert.Equal("signers", ex.Field);
    }

    [Fact]
    public async Task LinkIdCollision_RetriesOnce()
    {
        var f = new Fixture(true, true, false).Staged();

        await f.Run();

        Assert.Equal(2, f.Store.ExistsCalls);
        Assert.Single(f.Store.Added);
    }

    [Fact]
    public async Task LinkIdCollisionTwice_Throws()
    {
        var f = new Fixture(true, true, true).Staged();

        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Run());

        Assert.Empty(f.Blobs.Copied);
    }
}
