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
    public async Task Voided_404() // EC-033-4
    {
        await StartAsync();
        var (_, doc, _) = await CreateDocumentAsync();
        using (var voided = await _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/documents/{doc.Id:n}/void", _proUserId)))
            Assert.Equal(HttpStatusCode.OK, voided.StatusCode);

        using var r = await FinalAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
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
