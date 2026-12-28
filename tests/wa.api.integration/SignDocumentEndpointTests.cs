using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Documents;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-031-01 (F-SGN-002, AC-031-1/2/4, EC-031-1/3/5) and US-031-02 (FR-031-3, server-stamped sign time): POST /api/v1/sign/{linkId}/sign/{token}/signature over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.sign gate row is set.
/// </summary>
public class SignDocumentEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    // A valid 1x1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
    // RIFF....WEBP head padded to 64 bytes: the sniffer reads only the head.
    private static readonly byte[] WebP = [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50, .. new byte[52]];
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF\n");

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _proUserId;

    public async Task InitializeAsync()
    {
        _azurite = new SharedAzurite();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}").ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");

        _sql = new SharedMsSql();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        _proUserId = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = _proUserId, Email = "sign-pro@x.com", DisplayName = "Doc User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    private BlobServiceClient Blobs() =>
        new(new Uri($"http://127.0.0.1:{_azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort)}/{AzuriteBuilder.AccountName}"),
            new StorageSharedKeyCredential(AzuriteBuilder.AccountName, AzuriteBuilder.AccountKey));

    private async Task StartAsync()
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Sign);
        flag.Value = "true";
        await _db.SaveChangesAsync();
        await Blobs().GetBlobContainerClient(BlobPaths.StagingContainer).CreateIfNotExistsAsync();
        await Blobs().GetBlobContainerClient(BlobPaths.DocumentsContainer).CreateIfNotExistsAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (userId is { } id)
        {
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var mac = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{mac}"))}");
        }

        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    /// <summary>Stages a PDF and creates a two-signer document as the Pro sender.</summary>
    private async Task<(string LinkId, Document Doc, List<DocumentRecipient> Recipients)> CreateDocumentAsync()
    {
        using var draft = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/documents/draft", _proUserId,
            JsonSerializer.Serialize(new { files = new[] { new { name = "contract.pdf", sizeBytes = Pdf.Length, contentType = "application/pdf" } } })));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var draftBody = await JsonOf(draft);
        var draftId = draftBody.GetProperty("draftId").GetString()!;
        var fileId = draftBody.GetProperty("files")[0].GetProperty("fileId").GetString()!;
        var path = BlobPaths.StagingFile(Guid.Parse(draftId), Guid.Parse(fileId));
        var cut = path.IndexOf('/');
        using (var ms = new MemoryStream(Pdf))
            await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);

        using var created = await _client.SendAsync(Req(HttpMethod.Post, "/api/v1/documents", _proUserId, JsonSerializer.Serialize(new
        {
            draftId,
            files = new[] { new { fileId, name = "contract.pdf", sizeBytes = Pdf.Length, contentType = "application/pdf", retries = 0 } },
            title = "NDA 2026",
            signers = new[] { "first@example.com", "second@example.com" }
        })));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var linkId = (await JsonOf(created)).GetProperty("linkId").GetString()!;
        var doc = await _db.Set<Document>().AsNoTracking().SingleAsync();
        var recipients = await _db.Set<DocumentRecipient>().AsNoTracking().Where(r => r.DocumentId == doc.Id).OrderBy(r => r.Order).ToListAsync();
        return (linkId, doc, recipients);
    }

    private async Task<HttpResponseMessage> SignAsync(string linkId, Guid recipientId, string method, byte[] body, string? token = null)
    {
        token ??= SignerLinkToken.Create(recipientId, Encoding.UTF8.GetBytes(TestSecret));
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sign/{linkId}/sign/{token}/signature?method={method}") { Content = new ByteArrayContent(body) };
        return await _client!.SendAsync(request);
    }

    private async Task<HttpResponseMessage> DeclineAsync(string linkId, Guid recipientId, string? body, string? token = null)
    {
        token ??= SignerLinkToken.Create(recipientId, Encoding.UTF8.GetBytes(TestSecret));
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sign/{linkId}/sign/{token}/decline");
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await _client!.SendAsync(request);
    }

    private static string ReasonBody(string? reason) => JsonSerializer.Serialize(new { reason });

    private async Task<DocumentRecipient> RecipientAsync(Guid id) => await _db.Set<DocumentRecipient>().AsNoTracking().SingleAsync(x => x.Id == id);

    private async Task<int> DeclinedAuditCountAsync() => await _db.Set<AuditEntry>().CountAsync(a => a.Type == AuditEntryType.Declined);

    private async Task<JsonElement> TrackingAsync(string linkId)
    {
        using var r = await _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}", _proUserId));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await JsonOf(r);
    }

    private async Task<bool> BlobExistsAsync(string path)
    {
        var cut = path.IndexOf('/');
        return await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).ExistsAsync();
    }

    [Fact]
    public async Task Draw_Signs_201_RowsAuditBlobAndEvent_Atomic() // AC-031-1
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var r = await SignAsync(linkId, recipients[0].Id, "draw", Png);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal("signed", (await JsonOf(r)).GetProperty("state").GetString());
        var sig = await _db.Set<Signature>().AsNoTracking().SingleAsync();
        Assert.Equal(SignMethod.Draw, sig.Method);
        Assert.Equal(1, sig.PageNumber);
        var recipient = await _db.Set<DocumentRecipient>().AsNoTracking().SingleAsync(x => x.Id == recipients[0].Id);
        Assert.Equal(DocumentRecipientStatus.Signed, recipient.Status);
        Assert.Equal(sig.SignedAtUtc, recipient.SignedAtUtc);
        Assert.Equal(DocumentStatus.Signed, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
        var audit = await _db.Set<AuditEntry>().AsNoTracking().SingleAsync(a => a.DocumentId == doc.Id && a.Type == AuditEntryType.Signed);
        Assert.Equal(sig.SignedAtUtc, audit.AtUtc);
        Assert.True(await BlobExistsAsync(BlobPaths.DocumentSignature(doc.Id, recipients[0].Id)));
        Assert.Single(_factory!.Publisher.Published, e => e.Type == EventType.DocumentSigned);
    }

    [Fact]
    public async Task SignedAt_IsServerClock_SameInstantEverywhere() // US-031-02 AC 1/2, FR-031-3
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();
        var token = SignerLinkToken.Create(recipients[0].Id, Encoding.UTF8.GetBytes(TestSecret));
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sign/{linkId}/sign/{token}/signature?method=draw") { Content = new ByteArrayContent(Png) };
        request.Headers.Date = new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero); // a wrong client clock: the server must ignore it
        var before = DateTime.UtcNow;
        using var r = await _client!.SendAsync(request);
        var after = DateTime.UtcNow;

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var sig = await _db.Set<Signature>().AsNoTracking().SingleAsync();
        Assert.InRange(sig.SignedAtUtc, before.AddSeconds(-1), after.AddSeconds(1));
        Assert.Equal(sig.SignedAtUtc, (await JsonOf(r)).GetProperty("signedAt").GetDateTime());

        using var tracking = await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}", _proUserId));
        Assert.Equal(HttpStatusCode.OK, tracking.StatusCode);
        var body = await JsonOf(tracking);
        var signer = body.GetProperty("signers").EnumerateArray().Single(s => s.GetProperty("order").GetInt32() == recipients[0].Order);
        Assert.Equal(sig.SignedAtUtc, signer.GetProperty("signedAt").GetDateTime());
        var signed = body.GetProperty("activity").EnumerateArray().Single(a => a.GetProperty("type").GetString() == "signed");
        Assert.Equal(sig.SignedAtUtc, signed.GetProperty("at").GetDateTime());

        using var state = await _client.SendAsync(new HttpRequestMessage(HttpMethod.Get, $"/api/v1/sign/{linkId}/sign/{token}"));
        Assert.Equal(HttpStatusCode.OK, state.StatusCode);
        Assert.Equal(sig.SignedAtUtc, (await JsonOf(state)).GetProperty("signedAt").GetDateTime());
    }

    [Fact]
    public async Task Type_StoresPng_Method1() // AC-031-2
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var r = await SignAsync(linkId, recipients[0].Id, "type", Png);

        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        Assert.Equal(SignMethod.Type, (await _db.Set<Signature>().AsNoTracking().SingleAsync()).Method);
        var path = BlobPaths.DocumentSignature(doc.Id, recipients[0].Id);
        var cut = path.IndexOf('/');
        var props = (await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).GetPropertiesAsync()).Value;
        Assert.Equal("image/png", props.ContentType);
    }

    [Fact]
    public async Task SamePostTwice_201Then200_OneRowOneAudit() // AC-031-4, EC-031-1
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var first = await SignAsync(linkId, recipients[0].Id, "draw", Png);
        using var second = await SignAsync(linkId, recipients[0].Id, "draw", Png);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, await _db.Set<Signature>().CountAsync());
        Assert.Equal(1, await _db.Set<AuditEntry>().CountAsync(a => a.DocumentId == doc.Id && a.Type == AuditEntryType.Signed));
    }

    [Fact]
    public async Task ParallelPosts_OneRow_201And200() // AC-031-4 race
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        var results = await Task.WhenAll(SignAsync(linkId, recipients[0].Id, "draw", Png), SignAsync(linkId, recipients[0].Id, "draw", Png));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], results.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray());
        Assert.Equal(1, await _db.Set<Signature>().CountAsync());
    }

    [Fact]
    public async Task ParallelPosts_LastSigner_201And200_DocumentCompleted() // AC-031-4 race on the completing signer
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        using var first = await SignAsync(linkId, recipients[0].Id, "draw", Png);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);

        var results = await Task.WhenAll(SignAsync(linkId, recipients[1].Id, "draw", Png), SignAsync(linkId, recipients[1].Id, "draw", Png));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], results.Select(r => r.StatusCode).OrderBy(c => (int)c).ToArray());
        Assert.Equal(1, await _db.Set<Signature>().CountAsync(x => x.DocumentRecipientId == recipients[1].Id));
        Assert.Equal(2, await _db.Set<AuditEntry>().CountAsync(x => x.DocumentId == doc.Id && x.Type == AuditEntryType.Signed)); // first signer + exactly one for the last
        Assert.Equal(DocumentStatus.Completed, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task TwoMegabyteUpload_422_NoRowNoBlob() // EC-031-3
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        var big = new byte[2 * 1024 * 1024];
        Png.CopyTo(big, 0);

        using var r = await SignAsync(linkId, recipients[0].Id, "upload", big);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, r.StatusCode);
        Assert.Equal("SIGNATURE_TOO_LARGE", (await JsonOf(r)).GetProperty("code").GetString());
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
        Assert.False(await BlobExistsAsync(BlobPaths.DocumentSignature(doc.Id, recipients[0].Id)));
    }

    [Fact]
    public async Task SecondSignerFirst_409_NoRow() // EC-031-5
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await SignAsync(linkId, recipients[1].Id, "draw", Png);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("SIGN_STATE_CHANGED", (await JsonOf(r)).GetProperty("code").GetString());
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
    }

    [Fact]
    public async Task VoidedDocument_409_NoRow() // EC-031-5
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await _db.Set<Document>().Where(d => d.Id == doc.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Voided));

        using var r = await SignAsync(linkId, recipients[0].Id, "draw", Png);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
    }

    [Fact]
    public async Task BothSignInOrder_DocumentCompleted()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var first = await SignAsync(linkId, recipients[0].Id, "draw", Png);
        using var second = await SignAsync(linkId, recipients[1].Id, "upload", Png);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(DocumentStatus.Completed, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
        Assert.Equal(2, await _db.Set<Signature>().CountAsync());
    }

    [Fact]
    public async Task BadToken_404_NotFound()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await SignAsync(linkId, recipients[0].Id, "draw", Png, token: new string('a', 64));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Decline_WithReason_200_RecipientDeclined_AuditDeclined_TrackingShowsReason() // AC-031-5
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var r = await DeclineAsync(linkId, recipients[0].Id, ReasonBody("  Wrong name  "));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("declined", (await JsonOf(r)).GetProperty("state").GetString());
        var row = await RecipientAsync(recipients[0].Id);
        Assert.Equal(DocumentRecipientStatus.Declined, row.Status);
        Assert.Equal("Wrong name", row.DeclineReason);
        Assert.Equal(1, await DeclinedAuditCountAsync());
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
        Assert.DoesNotContain(_factory!.Publisher.Published, e => e.Type == EventType.DocumentSigned);
        var signers = (await TrackingAsync(linkId)).GetProperty("signers");
        Assert.Equal("declined", signers[0].GetProperty("status").GetString());
        Assert.Equal("Wrong name", signers[0].GetProperty("declineReason").GetString());
        Assert.Equal("stopped", signers[1].GetProperty("turn").GetString());
    }

    [Fact]
    public async Task Decline_WithoutReason_200_TrackingReasonNull() // AC2
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var empty = await DeclineAsync(linkId, recipients[0].Id, "{}");

        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Null((await RecipientAsync(recipients[0].Id)).DeclineReason);
        Assert.Equal(JsonValueKind.Null, (await TrackingAsync(linkId)).GetProperty("signers")[0].GetProperty("declineReason").ValueKind);
    }

    [Fact]
    public async Task Decline_NoBody_200()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await DeclineAsync(linkId, recipients[0].Id, null);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(DocumentRecipientStatus.Declined, (await RecipientAsync(recipients[0].Id)).Status);
    }

    [Fact]
    public async Task Decline_ReasonTooLong_400_Validation_NothingChanged()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await DeclineAsync(linkId, recipients[0].Id, ReasonBody(new string('x', DocumentRecipient.DeclineReasonMaxLength + 1)));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(r)).GetProperty("code").GetString());
        Assert.Equal(DocumentRecipientStatus.Pending, (await RecipientAsync(recipients[0].Id)).Status);
        Assert.Equal(0, await DeclinedAuditCountAsync());
    }

    [Fact]
    public async Task Decline_Twice_200_SingleAuditRow() // terminal
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var first = await DeclineAsync(linkId, recipients[0].Id, ReasonBody("No"));
        using var second = await DeclineAsync(linkId, recipients[0].Id, ReasonBody("Changed my mind"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal("No", (await RecipientAsync(recipients[0].Id)).DeclineReason);
        Assert.Equal(1, await DeclinedAuditCountAsync());
    }

    [Fact]
    public async Task Decline_ThenSecondSigner_CannotSign_409_DocumentNotCompleted()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();
        using var declined = await DeclineAsync(linkId, recipients[0].Id, null);

        using var r = await SignAsync(linkId, recipients[1].Id, "draw", Png);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
        Assert.NotEqual(DocumentStatus.Completed, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task Decline_ThenSign_409() // no un-decline
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();
        using var declined = await DeclineAsync(linkId, recipients[0].Id, null);

        using var r = await SignAsync(linkId, recipients[0].Id, "draw", Png);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(DocumentRecipientStatus.Declined, (await RecipientAsync(recipients[0].Id)).Status);
    }

    [Fact]
    public async Task Decline_SecondSignerFirst_409()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await DeclineAsync(linkId, recipients[1].Id, null);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("SIGN_STATE_CHANGED", (await JsonOf(r)).GetProperty("code").GetString());
        Assert.Equal(0, await DeclinedAuditCountAsync());
    }

    [Fact]
    public async Task Decline_VoidedDocument_409()
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await _db.Set<Document>().Where(d => d.Id == doc.Id).ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DocumentStatus.Voided));

        using var r = await DeclineAsync(linkId, recipients[0].Id, null);

        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal(DocumentRecipientStatus.Pending, (await RecipientAsync(recipients[0].Id)).Status);
    }

    [Fact]
    public async Task Decline_BadToken_404()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await DeclineAsync(linkId, recipients[0].Id, null, token: new string('a', 64));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task SvgUpload_400_Validation()
    {
        await StartAsync();
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var r = await SignAsync(linkId, recipients[0].Id, "upload", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"></svg>"));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(r)).GetProperty("code").GetString());
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
    }

    [Fact]
    public async Task WebpUpload_400_Validation_NothingStored()
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var r = await SignAsync(linkId, recipients[0].Id, "upload", WebP);

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var body = await JsonOf(r);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        var error = body.GetProperty("errors")[0];
        Assert.Equal("image", error.GetProperty("field").GetString());
        Assert.Equal("Use a PNG or JPEG image.", error.GetProperty("message").GetString());
        Assert.Equal(0, await _db.Set<Signature>().CountAsync());
        var path = BlobPaths.DocumentSignature(doc.Id, recipients[0].Id);
        var cut = path.IndexOf('/');
        Assert.False((await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).ExistsAsync()).Value);
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
        public RecordingPublisher Publisher { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEventPublisher>();
                services.AddSingleton<IEventPublisher>(Publisher);
            });
        }
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            lock (Published) Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
