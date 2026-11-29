using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Transfers;
using wa.domain;

namespace wa.application.unit.Transfers;

// Sent-transfer contract: a public link resolves once its transfer has been sent; every other case is one NotFound that carries
// no row and no files. The four public handlers share the lookup, so each is pinned here for an unsent transfer, with and
// without a valid unlock token: NotFound, no counter write, no SAS mint, no blob read, no zip trigger.
public class PublicTransferLookupTests
{
    private const string LinkId = "abcdefgh";

    private static Transfer NewTransfer(byte status, string? passwordHash = null) => new()
    {
        Id = Guid.NewGuid(),
        LinkId = LinkId,
        SenderName = "Alice",
        SenderEmail = "alice@example.com",
        Status = status,
        PasswordHash = passwordHash,
        MaxDownloads = -1
    };

    // ---- The lookup ----

    [Theory]
    [InlineData(1, PublicTransferState.Active)]
    [InlineData(5, PublicTransferState.Active)]
    [InlineData(2, PublicTransferState.Expired)]
    [InlineData(3, PublicTransferState.DownloadLimit)]
    [InlineData(0, PublicTransferState.NotFound)]
    [InlineData(4, PublicTransferState.NotFound)]
    [InlineData(6, PublicTransferState.NotFound)]
    [InlineData(255, PublicTransferState.NotFound)]
    public async Task Resolve_MapsEveryStatus(int status, PublicTransferState expected)
    {
        var store = new SpyStore { Transfer = NewTransfer((byte)status) };

        var result = await PublicTransferLookup.ResolveAsync(store, LinkId, CancellationToken.None);

        Assert.Equal(expected, result.State);
        Assert.Equal(expected == PublicTransferState.NotFound, result.Transfer is null);
        Assert.Equal(expected == PublicTransferState.NotFound ? 0 : 2, result.Files.Count);
        Assert.Equal(expected != PublicTransferState.NotFound, TransferStatus.IsPublic((byte)status));
    }

    [Fact]
    public async Task Resolve_NoRow_IsNotFoundWithoutTransferOrFiles()
    {
        var store = new SpyStore { Transfer = null };

        var result = await PublicTransferLookup.ResolveAsync(store, LinkId, CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.Transfer);
        Assert.Empty(result.Files);
    }

    [Fact]
    public async Task Resolve_MalformedLinkId_IsNotFoundEvenWhenARowMatches()
    {
        var store = new SpyStore { Transfer = NewTransfer(TransferStatus.Active) };

        var result = await PublicTransferLookup.ResolveAsync(store, "abcdefg!", CancellationToken.None);

        Assert.Equal(PublicTransferState.NotFound, result.State);
        Assert.Null(result.Transfer);
        Assert.Empty(result.Files);
    }

    // ---- Endpoint 5: unlock ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unlock_Draft_ReturnsNotFound_WithRightOrWrongPassword(bool rightPassword)
    {
        const string password = "right-pass";
        var transfer = NewTransfer(TransferStatus.Draft);
        transfer.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<string>().HashPassword(transfer.Id.ToString("n"), password);
        var store = new SpyStore { Transfer = transfer };
        var tokens = new SpyTokens { VerifyResult = true };
        var handler = new UnlockTransferHandler(store, tokens, NewTelemetry(), NullLogger<UnlockTransferHandler>.Instance);

        var result = await handler.Handle(new UnlockTransferCommand(LinkId, rightPassword ? password : "wrong-pass"), CancellationToken.None);

        Assert.Equal(UnlockState.NotFound, result.State);
        Assert.Null(result.Token);
        Assert.Null(result.SenderEmail);
        Assert.Equal(0, tokens.Mints); // no unlock token for an unsent transfer
        Assert.Equal(0, store.Writes);
    }

    // ---- Endpoint 6: one file ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FileDownloadUrl_Draft_ReturnsNotFound_NoCounterNoSas(bool tokenValid)
    {
        var fileId = Guid.NewGuid();
        var store = new SpyStore { Transfer = NewTransfer(TransferStatus.Draft, "hash"), DraftFiles = [new PublicFileItem(fileId, "a.txt", 10)] };
        var minter = new SpyMinter();
        var handler = new GetFileDownloadUrlHandler(
            store, minter, new SpyTokens { VerifyResult = tokenValid }, NewTelemetry(), NullLogger<GetFileDownloadUrlHandler>.Instance, TimeProvider.System);

        var result = await handler.Handle(new GetFileDownloadUrlQuery(LinkId, fileId.ToString("n"), Token: "any.jwt.token"), CancellationToken.None);

        Assert.Equal(FileDownloadState.NotFound, result.State);
        Assert.Null(result.Url);
        Assert.Null(result.SenderEmail);
        Assert.Equal(0, store.Writes); // no DownloadsCount change, no DownloadEvent row
        Assert.Equal(0, minter.Mints);
    }

    // ---- Endpoint 7: download all ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DownloadAllUrl_Draft_ReturnsNotFound_NoCounterNoSasNoZipTrigger(bool tokenValid)
    {
        var store = new SpyStore { Transfer = NewTransfer(TransferStatus.Draft, "hash") };
        var minter = new SpyMinter();
        var blobs = new SpyBlobs();
        var handler = new GetDownloadAllUrlHandler(
            store, minter, blobs, new SpyTokens { VerifyResult = tokenValid }, NewTelemetry(),
            new ConfigurationBuilder().Build(), NullLogger<GetDownloadAllUrlHandler>.Instance);

        var result = await handler.Handle(new GetDownloadAllUrlQuery(LinkId, Token: "any.jwt.token"), CancellationToken.None);

        Assert.Equal(DownloadAllState.NotFound, result.State);
        Assert.Null(result.Url);
        Assert.Null(result.SenderEmail);
        Assert.Equal(0, store.Writes);
        Assert.Equal(0, minter.Mints);
        Assert.Equal(0, blobs.Calls); // the zip is neither looked up nor triggered
    }

    [Theory]
    [InlineData(2, true, true, DownloadAllState.Expired)]
    [InlineData(2, true, false, DownloadAllState.Expired)]
    [InlineData(2, false, false, DownloadAllState.Expired)]
    [InlineData(3, true, true, DownloadAllState.DownloadLimit)]
    [InlineData(3, true, false, DownloadAllState.DownloadLimit)]
    [InlineData(3, false, false, DownloadAllState.DownloadLimit)]
    public async Task DownloadAllUrl_TerminalStatus_AnswersItsState_GatedOrNot_NothingWritten(int status, bool gated, bool tokenValid, DownloadAllState expected)
    {
        var store = new SpyStore { Transfer = NewTransfer((byte)status, gated ? "hash" : null) };
        var minter = new SpyMinter();
        var blobs = new SpyBlobs();
        var handler = new GetDownloadAllUrlHandler(
            store, minter, blobs, new SpyTokens { VerifyResult = tokenValid }, NewTelemetry(),
            new ConfigurationBuilder().Build(), NullLogger<GetDownloadAllUrlHandler>.Instance);

        var result = await handler.Handle(new GetDownloadAllUrlQuery(LinkId, Token: "any.jwt.token"), CancellationToken.None);

        Assert.Equal(expected, result.State);
        Assert.Equal("alice@example.com", result.SenderEmail);
        Assert.Null(result.Url);
        Assert.Equal(0, store.Writes);
        Assert.Equal(0, minter.Mints);
        Assert.Equal(0, blobs.Calls); // no zip lookup, so no zip trigger
    }

    // ---- Stubs ----

    private static WaTelemetryReporter NewTelemetry() =>
        new(NullLogger<WaTelemetryReporter>.Instance, Encoding.UTF8.GetBytes("unit-test-key"));

    private sealed class SpyStore : IPublicTransferStore
    {
        public Transfer? Transfer { get; set; }

        /// <summary>File rows the stub returns for every row, including a draft; the lookup, not the store, must drop them.</summary>
        public IReadOnlyList<PublicFileItem> DraftFiles { get; set; } =
        [
            new PublicFileItem(Guid.NewGuid(), "first.txt", 10),
            new PublicFileItem(Guid.NewGuid(), "second.txt", 20)
        ];

        /// <summary>Count of RecordSingleFileDownloadAsync and RecordZipDownloadAsync calls.</summary>
        public int Writes { get; private set; }

        public Task<(Transfer?, IReadOnlyList<PublicFileItem>)> GetByLinkIdAsync(string linkId, CancellationToken ct) =>
            Task.FromResult<(Transfer?, IReadOnlyList<PublicFileItem>)>((Transfer, Transfer is null ? [] : DraftFiles));

        public Task<SingleFileDownloadResult> RecordSingleFileDownloadAsync(Guid transferId, Guid fileId, string? ipHash, string? uaHash, string? userAgentFamily, CancellationToken ct)
        {
            Writes++;
            return Task.FromResult(new SingleFileDownloadResult(SingleFileDownloadOutcome.Recorded));
        }

        public Task<SingleFileDownloadResult> RecordZipDownloadAsync(Guid transferId, string? ipHash, string? uaHash, string? userAgentFamily, CancellationToken ct)
        {
            Writes++;
            return Task.FromResult(new SingleFileDownloadResult(SingleFileDownloadOutcome.Recorded));
        }
    }

    private sealed class SpyTokens : IUnlockTokenMinter
    {
        public bool VerifyResult { get; set; }
        public int Mints { get; private set; }

        public string Mint(string linkId)
        {
            Mints++;
            return "stub.jwt." + linkId;
        }

        public bool Verify(string? token, string expectedSub) => VerifyResult;
    }

    private sealed class SpyMinter : IBlobSasMinter
    {
        public int Mints { get; private set; }

        public Uri MintDraftUpload(string draftId, string fileId) => throw new NotSupportedException();

        public Uri MintRecipientFile(string transferId, string fileId, string respContentDisposition)
        {
            Mints++;
            return new Uri("https://blob.example/file?sig=x");
        }

        public Uri MintRecipientZip(string transferId)
        {
            Mints++;
            return new Uri("https://blob.example/zip?sig=x");
        }
    }

    private sealed class SpyBlobs : IBlobStore
    {
        public int Calls { get; private set; }

        public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(false);
        }

        public Task UploadAsync(string path, Stream content, CancellationToken cancellationToken = default) { Calls++; return Task.CompletedTask; }
        public Task<Stream> DownloadAsync(string path, CancellationToken cancellationToken = default) { Calls++; throw new NotSupportedException(); }
        public Task CopyAsync(string sourcePath, string destinationPath, CancellationToken cancellationToken = default) { Calls++; return Task.CompletedTask; }
        public Task<long> GetSizeAsync(string path, CancellationToken cancellationToken = default) { Calls++; throw new NotSupportedException(); }
        public Task DeleteAsync(string path, CancellationToken cancellationToken = default) { Calls++; return Task.CompletedTask; }
    }
}
