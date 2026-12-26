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
/// US-030-04 (F-SGN-001, FR-030-7, AC-030-4, EC-030-4, AC-032-4): POST /api/v1/documents/{id}/void over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.sign gate row is set.
/// </summary>
public class VoidDocumentEndpointTests : IAsyncLifetime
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
        _db.Set<AppUser>().Add(new AppUser { Id = _proUserId, Email = "void-pro@x.com", DisplayName = "Doc User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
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

    private async Task<HttpResponseMessage> VoidAsync(string id, Guid? user) =>
        await _client!.SendAsync(Req(HttpMethod.Post, $"/api/v1/documents/{id}/void", user));

    private async Task<JsonElement> SignerStateAsync(string linkId, Guid recipientId)
    {
        var token = SignerLinkToken.Create(recipientId, Encoding.UTF8.GetBytes(TestSecret));
        using var r = await _client!.GetAsync($"/api/v1/sign/{linkId}/sign/{token}");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await JsonOf(r);
    }

    private async Task<int> VoidedAuditCountAsync() => await _db.Set<AuditEntry>().CountAsync(a => a.Type == AuditEntryType.Voided);

    [Fact]
    public async Task SignerTwoPending_Void_200_StatusVoided_AuditActorSender_EventPublished() // AC-030-4, AC-032-4
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        using (var signed = await SignAsync(linkId, recipients[0].Id, "draw", Png)) Assert.Equal(HttpStatusCode.Created, signed.StatusCode);

        using var r = await VoidAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("voided", (await JsonOf(r)).GetProperty("status").GetString());
        Assert.Equal(DocumentStatus.Voided, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
        var audit = await _db.Set<AuditEntry>().AsNoTracking().SingleAsync(a => a.DocumentId == doc.Id && a.Type == AuditEntryType.Voided);
        Assert.Equal("void-pro@x.com", audit.ActorEmail);
        Assert.Single(_factory!.Publisher.Published, e => e.Type == EventType.DocumentVoided);
        var tracking = await TrackingAsync(linkId);
        Assert.Equal("voided", tracking.GetProperty("status").GetString());
        var last = tracking.GetProperty("activity").EnumerateArray().Last();
        Assert.Equal("voided", last.GetProperty("type").GetString());
        Assert.Equal("void-pro@x.com", last.GetProperty("actor").GetString());
    }

    [Fact]
    public async Task AfterVoid_SignerTwoLink_ShowsVoided_WithSenderName_AndSign409() // AC-030-4, D-40
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        using (var signed = await SignAsync(linkId, recipients[0].Id, "draw", Png)) Assert.Equal(HttpStatusCode.Created, signed.StatusCode);
        using (var voided = await VoidAsync(doc.Id.ToString("n"), _proUserId)) Assert.Equal(HttpStatusCode.OK, voided.StatusCode);

        var state = await SignerStateAsync(linkId, recipients[1].Id);

        Assert.Equal("voided", state.GetProperty("state").GetString());
        Assert.Equal("Doc User", state.GetProperty("senderName").GetString());
        using var sign = await SignAsync(linkId, recipients[1].Id, "draw", Png);
        Assert.Equal(HttpStatusCode.Conflict, sign.StatusCode);
        Assert.Equal("SIGN_STATE_CHANGED", (await JsonOf(sign)).GetProperty("code").GetString());
        Assert.Equal(1, await _db.Set<Signature>().CountAsync()); // only signer 1's
    }

    [Fact]
    public async Task VoidTwice_200Then200_SingleAuditRow_SingleEvent()
    {
        await StartAsync();
        var (_, doc, _) = await CreateDocumentAsync();

        using var first = await VoidAsync(doc.Id.ToString("n"), _proUserId);
        using var second = await VoidAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, await VoidedAuditCountAsync());
        Assert.Single(_factory!.Publisher.Published, e => e.Type == EventType.DocumentVoided);
    }

    [Fact]
    public async Task CompletedDocument_409_SignStateChanged_StatusStaysCompleted() // EC-030-4
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        foreach (var r in recipients)
        {
            using var signed = await SignAsync(linkId, r.Id, "draw", Png);
            Assert.Equal(HttpStatusCode.Created, signed.StatusCode);
        }

        using var res = await VoidAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal("SIGN_STATE_CHANGED", (await JsonOf(res)).GetProperty("code").GetString());
        Assert.Equal(DocumentStatus.Completed, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
        Assert.Equal(0, await VoidedAuditCountAsync());
    }

    [Fact]
    public async Task DeclinedDocument_409()
    {
        await StartAsync();
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        using (var declined = await DeclineAsync(linkId, recipients[0].Id, ReasonBody("no"))) Assert.Equal(HttpStatusCode.OK, declined.StatusCode);

        using var res = await VoidAsync(doc.Id.ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        Assert.Equal(0, await VoidedAuditCountAsync());
    }

    [Fact]
    public async Task ForeignOwner_404_NotFound()
    {
        await StartAsync();
        var (_, doc, _) = await CreateDocumentAsync();
        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        var other = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = other, Email = "void-other@x.com", DisplayName = "Other", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();

        using var res = await VoidAsync(doc.Id.ToString("n"), other);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(res)).GetProperty("code").GetString());
        Assert.Equal(DocumentStatus.Sending, (await _db.Set<Document>().AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task UnknownId_404()
    {
        await StartAsync();

        using var res = await VoidAsync(Guid.NewGuid().ToString("n"), _proUserId);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }

    [Fact]
    public async Task NoSession_401()
    {
        await StartAsync();

        using var res = await VoidAsync(Guid.NewGuid().ToString("n"), null);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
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
