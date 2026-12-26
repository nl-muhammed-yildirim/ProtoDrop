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
/// US-033-01 (F-SGN-004, AC-033-1/3, EC-033-4): GET /api/v1/documents/{id}/final over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.sign gate row is set.
/// </summary>
public class DocumentFinalEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    // A valid 1x1 PNG.
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");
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
        _db.Set<AppUser>().Add(new AppUser { Id = _proUserId, Email = "final-pro@x.com", DisplayName = "Doc User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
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

    private async Task<HttpResponseMessage> FinalAsync(string id, Guid? user) =>
        await _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/documents/{id}/final", user));

    private async Task<HttpResponseMessage> PartyFinalAsync(string linkId, string token) =>
        await _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}/final/{token}", null));

    private static string FinalToken(Guid docId, Guid partyId) => FinalLinkToken.Create(docId, partyId, Encoding.UTF8.GetBytes(TestSecret));

    private async Task<JsonElement> TrackingAsync(string linkId)
    {
        using var r = await _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}", _proUserId));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await JsonOf(r);
    }

    private async Task<bool> BlobExistsAsync(string path)
    {
        var cut = path.IndexOf('/');
        return (await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).ExistsAsync()).Value;
    }

    private async Task CompleteAsync(string linkId, List<DocumentRecipient> recipients)
    {
        foreach (var r in recipients)
        {
            using var signed = await SignAsync(linkId, r.Id, "draw", Png);
            Assert.Equal(HttpStatusCode.Created, signed.StatusCode);
        }
    }

    [Fact]
    public async Task Anonymous_401()
    {
        await StartAsync();

        using var r = await FinalAsync(Guid.NewGuid().ToString("n"), null);

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task ForeignOwner_404()
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);
        var other = Guid.NewGuid();
        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        _db.Set<AppUser>().Add(new AppUser { Id = other, Email = "final-other@x.com", DisplayName = "Other", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        using var r = await FinalAsync(doc.Id.ToString("n"), other);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Sending_404()
    {
        await StartAsync();
        var (_, doc, _) = await CreateDocumentAsync();

        using var r = await FinalAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task Voided_404_NoFinalBlob_TrailShowsVoided() // US-033-03 AC 2, EC-033-4
    {
        await StartAsync();
        var (linkId, doc, _) = await CreateDocumentAsync();
        using (var voided = await _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/documents/{doc.Id:n}/void", _proUserId)))
            Assert.Equal(HttpStatusCode.OK, voided.StatusCode);

        using var r = await FinalAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        Assert.False(await BlobExistsAsync(BlobPaths.DocumentFinal(doc.Id)));
        var tracking = await TrackingAsync(linkId);
        Assert.Contains(tracking.GetProperty("activity").EnumerateArray(), a => a.GetProperty("type").GetString() == "voided");
    }

    [Fact]
    public async Task Completed_Manifest_IsTheSignatureRows_MatchingSignedAuditEntries() // US-033-03 AC 1
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);

        var ctx = await _factory!.Services.GetRequiredService<IDocumentFinalSource>().GetAsync(doc.Id, default);

        Assert.NotNull(ctx);
        Assert.Equal(DocumentStatus.Completed, ctx.Status);
        Assert.Equal([1, 2], ctx.Signers.Select(s => s.Order));
        Assert.Equal(recipients.Select(r => BlobPaths.DocumentSignature(doc.Id, r.Id)), ctx.Signers.Select(s => s.SigBlobPath));
        var signed = await _db.Set<AuditEntry>().AsNoTracking()
            .Where(a => a.DocumentId == doc.Id && a.Type == AuditEntryType.Signed)
            .OrderBy(a => a.AtUtc).ThenBy(a => a.Id).ToListAsync();
        Assert.Equal(2, signed.Count);
        Assert.Equal(["first@example.com", "second@example.com"], signed.Select(a => a.ActorEmail));
        Assert.Equal(signed.Select(a => a.AtUtc), ctx.Signers.Select(s => s.SignedAtUtc));
        var tracking = await TrackingAsync(linkId);
        Assert.All(tracking.GetProperty("signers").EnumerateArray(), s => Assert.Equal("draw", s.GetProperty("method").GetString()));
    }

    [Fact]
    public async Task Declined_NoGhostSignature_ManifestIsTheSignedSetOnly() // US-033-03 alt flow
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        using (var signed = await SignAsync(linkId, recipients[0].Id, "draw", Png))
            Assert.Equal(HttpStatusCode.Created, signed.StatusCode);
        var token = SignerLinkToken.Create(recipients[1].Id, Encoding.UTF8.GetBytes(TestSecret));
        using (var declined = await _client!.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"/api/v1/sign/{linkId}/sign/{token}/decline")
        { Content = new StringContent(JsonSerializer.Serialize(new { reason = "Wrong name" }), Encoding.UTF8, "application/json") }))
            Assert.Equal(HttpStatusCode.OK, declined.StatusCode);
        var ghostBlob = new BlobRef { Id = Guid.NewGuid(), BlobPath = BlobPaths.DocumentSignature(doc.Id, recipients[1].Id), SizeBytes = 1, RefCount = 1, CreatedAtUtc = DateTime.UtcNow };
        _db.Set<BlobRef>().Add(ghostBlob);
        await _db.SaveChangesAsync();
        _db.Set<Signature>().Add(new Signature { Id = Guid.NewGuid(), DocumentRecipientId = recipients[1].Id, Method = SignMethod.Draw, SigBlobRefId = ghostBlob.Id, PageNumber = 1, SignedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        var ctx = await _factory!.Services.GetRequiredService<IDocumentFinalSource>().GetAsync(doc.Id, default);

        Assert.NotNull(ctx);
        var only = Assert.Single(ctx.Signers);
        Assert.Equal(1, only.Order);
        Assert.Equal(BlobPaths.DocumentSignature(doc.Id, recipients[0].Id), only.SigBlobPath);
        using (var r = await FinalAsync(doc.Id.ToString("n"), _proUserId))
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
        var tracking = await TrackingAsync(linkId);
        Assert.Equal(JsonValueKind.Null, tracking.GetProperty("signers")[1].GetProperty("method").ValueKind);
    }

    [Fact]
    public async Task Completed_NoBlob_202_PollAfter2() // AC-033-1
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);

        using var r = await FinalAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        Assert.Equal(2, (await JsonOf(r)).GetProperty("pollAfterSec").GetInt32());
    }

    [Fact]
    public async Task Completed_WithFinalBlob_200_ReadOnlySasSignedPdf() // AC-033-3
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);
        var path = BlobPaths.DocumentFinal(doc.Id);
        var cut = path.IndexOf('/');
        using (var ms = new MemoryStream(Pdf))
            await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);

        using var r = await FinalAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var url = (await JsonOf(r)).GetProperty("url").GetString()!;
        Assert.Contains("final.pdf", url);
        Assert.Contains("sp=r", url);
        Assert.Contains("signed.pdf", url);
    }

    [Fact]
    public async Task PartyLink_OwnerAndSigner_200_ReadOnlySas_NoCookie() // AC-033-2
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);
        var path = BlobPaths.DocumentFinal(doc.Id);
        var cut = path.IndexOf('/');
        using (var ms = new MemoryStream(Pdf))
            await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);

        foreach (var party in new[] { doc.OwnerAppUserId, recipients[0].Id })
        {
            using var r = await PartyFinalAsync(linkId, FinalToken(doc.Id, party));

            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            var url = (await JsonOf(r)).GetProperty("url").GetString()!;
            Assert.Contains("final.pdf", url);
            Assert.Contains("sp=r", url);
            Assert.Contains("signed.pdf", url);
        }
    }

    [Fact]
    public async Task PartyLink_NoBlob_202()
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);

        using var r = await PartyFinalAsync(linkId, FinalToken(doc.Id, recipients[1].Id));

        Assert.Equal(HttpStatusCode.Accepted, r.StatusCode);
        Assert.Equal(2, (await JsonOf(r)).GetProperty("pollAfterSec").GetInt32());
    }

    [Fact]
    public async Task PartyLink_SignerToken_ForeignParty_Sending_404()
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using (var sending = await PartyFinalAsync(linkId, FinalToken(doc.Id, doc.OwnerAppUserId)))
            Assert.Equal(HttpStatusCode.NotFound, sending.StatusCode);

        await CompleteAsync(linkId, recipients);

        using (var signerLink = await PartyFinalAsync(linkId, SignerLinkToken.Create(recipients[0].Id, Encoding.UTF8.GetBytes(TestSecret))))
            Assert.Equal(HttpStatusCode.NotFound, signerLink.StatusCode);
        using (var foreign = await PartyFinalAsync(linkId, FinalToken(doc.Id, Guid.NewGuid())))
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
    }

    [Fact]
    public async Task AfterRetention_OwnerAndPartyLink_410_FinalDocumentHasExpired() // EC-033-3
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await CompleteAsync(linkId, recipients);
        var path = BlobPaths.DocumentFinal(doc.Id);
        var cut = path.IndexOf('/');
        using (var ms = new MemoryStream(Pdf))
            await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);
        var token = FinalToken(doc.Id, recipients[0].Id);
        var other = Guid.NewGuid();
        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        _db.Set<AppUser>().Add(new AppUser { Id = other, Email = "final-other@x.com", DisplayName = "Other", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        var handler = new DeleteEndedDocumentsHandler(
            new DocumentRetentionStore(_factory!.Services.GetRequiredService<IDbContextFactory<WaDbContext>>(), TimeProvider.System),
            _factory.Services.GetRequiredService<IBlobStore>(),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<DeleteEndedDocumentsHandler>.Instance);
        Assert.Equal(1, await handler.RunAsync(DateTime.UtcNow.AddDays(91), default));

        foreach (var response in new[] { await FinalAsync(doc.Id.ToString("n"), _proUserId), await PartyFinalAsync(linkId, token) })
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.Gone, response.StatusCode);
                var problem = await JsonOf(response);
                Assert.Equal("LINK_EXPIRED", problem.GetProperty("code").GetString());
                Assert.Equal("The final document has expired.", problem.GetProperty("details").GetString());
            }
        }

        Assert.False(await BlobExistsAsync(path));
        using (var foreign = await FinalAsync(doc.Id.ToString("n"), other))
            Assert.Equal(HttpStatusCode.NotFound, foreign.StatusCode);
        using (var wrongToken = await PartyFinalAsync(linkId, FinalToken(Guid.NewGuid(), recipients[0].Id)))
            Assert.Equal(HttpStatusCode.NotFound, wrongToken.StatusCode);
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
