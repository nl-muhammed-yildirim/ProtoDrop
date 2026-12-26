using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using Azure.Storage;
using Azure.Storage.Blobs;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.UseCases.Documents;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-030-01 (F-SGN-001, D-40): the draft, create and tracking routes for documents over a real host.
/// Fresh Azurite + SQL 2022 per fact (cold FlagsCache); the host starts after the feature.sign gate row is set.
/// </summary>
public class DocumentEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private SharedAzurite _azurite = null!;
    private SharedMsSql _sql = null!;
    private WaDbContext _db = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _proUserId;
    private Guid _freeUserId;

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

        _proUserId = await SeedUserAsync("pro", "doc-pro@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "doc-free@x.com");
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

    private async Task<Guid> SeedUserAsync(string planCode, string email)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == planCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Doc User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Sign);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        await Blobs().GetBlobContainerClient(BlobPaths.StagingContainer).CreateIfNotExistsAsync();
        await Blobs().GetBlobContainerClient(BlobPaths.DocumentsContainer).CreateIfNotExistsAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private HttpRequestMessage Req(HttpMethod method, string url, Guid? userId, string? body = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (userId is { } id)
        {
            // Forged wa.session cookie, same idiom as AlbumEndpointTests.Req.
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }
        return request;
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj\n<<>>\nendobj\ntrailer\n<<>>\n%%EOF\n");

    private sealed record Staged(string DraftId, string FileId, long Size);

    /// <summary>Drafts one file and stages the bytes straight into the staging container (the SAS upload is the browser's job).</summary>
    private async Task<Staged> StageAsync(Guid userId, byte[] bytes, string name = "contract.pdf")
    {
        using var draft = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/documents/draft", userId,
            JsonSerializer.Serialize(new { files = new[] { new { name, sizeBytes = bytes.Length, contentType = "application/pdf" } } })));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var body = await JsonOf(draft);
        var draftId = body.GetProperty("draftId").GetString()!;
        var fileId = body.GetProperty("files")[0].GetProperty("fileId").GetString()!;
        Assert.StartsWith("http", body.GetProperty("files")[0].GetProperty("uploadUrl").GetString());
        var path = BlobPaths.StagingFile(Guid.Parse(draftId), Guid.Parse(fileId));
        var cut = path.IndexOf('/');
        using var ms = new MemoryStream(bytes);
        await Blobs().GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);
        return new Staged(draftId, fileId, bytes.Length);
    }

    private HttpRequestMessage Create(Guid? userId, Staged s, string title, string[] signers, string? key = null, string name = "contract.pdf") =>
        Req(HttpMethod.Post, "/api/v1/documents", userId, JsonSerializer.Serialize(new
        {
            draftId = s.DraftId,
            files = new[] { new { fileId = s.FileId, name, sizeBytes = s.Size, contentType = "application/pdf", retries = 0 } },
            title,
            signers
        }), key);

    [Fact]
    public async Task Pro_Creates_Document_SignersInOrder_BlobCopied_EventPublished_AndTrackingReads() // FR-030-1, D-40
    {
        await StartAsync(gateOn: true);
        var staged = await StageAsync(_proUserId, Pdf);

        using var created = await _client!.SendAsync(Create(_proUserId, staged, "NDA 2026", ["First@Example.com", "second@example.com"]));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var body = await JsonOf(created);
        var linkId = body.GetProperty("linkId").GetString()!;
        Assert.Equal(8, linkId.Length);
        Assert.Equal("sending", body.GetProperty("status").GetString());
        Assert.Equal(2, body.GetProperty("signerCount").GetInt32());

        var doc = await _db.Set<Document>().AsNoTracking().SingleAsync();
        Assert.Equal(_proUserId, doc.OwnerAppUserId);
        Assert.Equal(DocumentStatus.Sending, doc.Status);
        var recipients = await _db.Set<DocumentRecipient>().AsNoTracking().Where(r => r.DocumentId == doc.Id).OrderBy(r => r.Order).ToListAsync();
        Assert.Equal(["first@example.com", "second@example.com"], recipients.Select(r => r.Address).ToArray());
        Assert.Equal([1, 2], recipients.Select(r => r.Order).ToArray());
        Assert.All(recipients, r => Assert.Equal(DocumentRecipientStatus.Pending, r.Status));

        var source = await _db.Set<BlobRef>().AsNoTracking().SingleAsync(b => b.Id == doc.SourceBlobRefId);
        Assert.Equal(BlobPaths.DocumentSource(doc.Id), source.BlobPath);
        Assert.Equal(Pdf.Length, source.SizeBytes);
        var copied = Blobs().GetBlobContainerClient(BlobPaths.DocumentsContainer).GetBlobClient($"{doc.Id:n}/source.pdf");
        Assert.True((await copied.ExistsAsync()).Value);

        var envelope = Assert.Single(_factory!.Publisher.Published);
        Assert.Equal(EventType.DocumentCreated, envelope.Type);

        using var tracking = await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}", _proUserId));
        Assert.Equal(HttpStatusCode.OK, tracking.StatusCode);
        var t = await JsonOf(tracking);
        Assert.Equal("NDA 2026", t.GetProperty("title").GetString());
        Assert.Equal(2, t.GetProperty("signers").GetArrayLength());
        Assert.Equal("pending", t.GetProperty("signers")[0].GetProperty("status").GetString());
        Assert.Equal("first@example.com", t.GetProperty("signers")[0].GetProperty("email").GetString());
        Assert.Equal("active", t.GetProperty("signers")[0].GetProperty("turn").GetString());
        Assert.Equal("waiting", t.GetProperty("signers")[1].GetProperty("turn").GetString());
        Assert.Equal(1, t.GetProperty("signers")[0].GetProperty("order").GetInt32());

        using var foreign = await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}", _freeUserId));
        Assert.Equal("FORBIDDEN", (await JsonOf(foreign)).GetProperty("code").GetString()); // plan gate first
    }

    [Fact]
    public async Task Free_Draft_Answers403_Forbidden() // D-40
    {
        await StartAsync(gateOn: true);

        using var r = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/documents/draft", _freeUserId,
            "{\"files\":[{\"name\":\"a.pdf\",\"sizeBytes\":10,\"contentType\":\"application/pdf\"}]}"));

        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
        Assert.Equal("FORBIDDEN", (await JsonOf(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task NotAPdf_Answers400_AndNothingPersisted() // D-40: PDF only
    {
        await StartAsync(gateOn: true);
        var staged = await StageAsync(_proUserId, Encoding.ASCII.GetBytes("this is plain text, not a pdf"));

        using var r = await _client!.SendAsync(Create(_proUserId, staged, "Fake", ["a@example.com"]));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(r)).GetProperty("code").GetString());
        Assert.Equal(0, await _db.Set<Document>().AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task NoSigners_Answers400() // FR-030-1
    {
        await StartAsync(gateOn: true);
        var staged = await StageAsync(_proUserId, Pdf);

        using var r = await _client!.SendAsync(Create(_proUserId, staged, "No signers", []));

        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("VALIDATION", (await JsonOf(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task SameIdempotencyKey_Replays_OneDocument()
    {
        await StartAsync(gateOn: true);
        var staged = await StageAsync(_proUserId, Pdf);

        using var first = await _client!.SendAsync(Create(_proUserId, staged, "Once", ["a@example.com"], key: "doc-key-1"));
        using var second = await _client.SendAsync(Create(_proUserId, staged, "Once", ["a@example.com"], key: "doc-key-1"));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal((await JsonOf(first)).GetProperty("id").GetString(), (await JsonOf(second)).GetProperty("id").GetString());
        Assert.Equal(1, await _db.Set<Document>().AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task NoSession_Answers401()
    {
        await StartAsync(gateOn: true);

        using var r = await _client!.SendAsync(Req(HttpMethod.Post, "/api/v1/documents/draft", null, "{\"files\":[]}"));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(r)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_AllRoutes_Answer404_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        foreach (var request in new[]
        {
            Req(HttpMethod.Post, "/api/v1/documents/draft", _proUserId, "{\"files\":[]}"),
            Req(HttpMethod.Post, "/api/v1/documents", _proUserId, "{}"),
            Req(HttpMethod.Get, "/api/v1/sign/abcd1234", _proUserId),
            Req(HttpMethod.Get, "/api/v1/sign/abcd1234/sign/" + new string('a', 64), null),
            Req(HttpMethod.Post, "/api/v1/sign/abcd1234/sign/" + new string('a', 64) + "/signature?method=draw", null)
        })
        {
            using var r = await _client!.SendAsync(request);
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("FEATURE_DISABLED", (await JsonOf(r)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Tracking_UnknownOrMalformedLink_Answers404()
    {
        await StartAsync(gateOn: true);

        using var malformed = await _client!.SendAsync(Req(HttpMethod.Get, "/api/v1/sign/not-a-link", _proUserId));
        using var unknown = await _client.SendAsync(Req(HttpMethod.Get, "/api/v1/sign/abcd2345", _proUserId));

        Assert.Equal("NOT_FOUND", (await JsonOf(malformed)).GetProperty("code").GetString());
        Assert.Equal("NOT_FOUND", (await JsonOf(unknown)).GetProperty("code").GetString());
    }

    /// <summary>Stages and creates a two-signer document as the Pro sender; returns the link id, the document and its signers by order.</summary>
    private async Task<(string LinkId, Document Doc, List<DocumentRecipient> Recipients)> CreateDocumentAsync()
    {
        var staged = await StageAsync(_proUserId, Pdf);
        using var created = await _client!.SendAsync(Create(_proUserId, staged, "NDA 2026", ["first@example.com", "second@example.com"]));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var linkId = (await JsonOf(created)).GetProperty("linkId").GetString()!;
        var doc = await _db.Set<Document>().AsNoTracking().SingleAsync();
        var recipients = await _db.Set<DocumentRecipient>().AsNoTracking().Where(r => r.DocumentId == doc.Id).OrderBy(r => r.Order).ToListAsync();
        return (linkId, doc, recipients);
    }

    [Fact]
    public async Task ViewedEntry_DedupsWithin24h_PerRecipient_Atomically() // AC-032-1, AC-032-5, EC-032-1, EC-032-2
    {
        await StartAsync(gateOn: true);
        var (_, doc, recipients) = await CreateDocumentAsync();
        var audit = _factory!.Services.GetRequiredService<wa.application.UseCases.Documents.IDocumentAuditStore>();
        var t0 = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var r1 = recipients[0];
        var r2 = recipients[1];
        Task<bool> View(DocumentRecipient? r, DateTime at, string? ipHash = null) =>
            audit.TryAddViewAsync(AuditEntry.Viewed(doc.Id, r?.Id, r?.Address, ipHash, null, at), r?.Id, CancellationToken.None);

        Assert.True(await View(r1, t0));
        Assert.False(await View(r1, t0.AddMinutes(1)));
        Assert.True(await View(r2, t0.AddMinutes(1)));
        Assert.True(await View(r1, t0.AddHours(24)));
        Assert.True(await View(null, t0));
        Assert.False(await View(null, t0.AddMinutes(1)));

        var parallel = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => View(r2, t0.AddDays(3))));
        Assert.Equal(1, parallel.Count(x => x));

        var rows = await _db.Set<AuditEntry>().AsNoTracking().Where(e => e.DocumentId == doc.Id && e.Type == AuditEntryType.Viewed).ToListAsync();
        Assert.Equal(5, rows.Count);
        Assert.Null(rows.Single(e => e.AtUtc == t0 && e.ActorEmail == r1.Address).IpHash);
    }

    [Fact]
    public async Task Tracking_ListsActivityOldestFirst_WithActor_NoIpOrHash() // AC-032-3, AC-032-4
    {
        await StartAsync(gateOn: true);
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        var r1 = recipients[0];
        var now = DateTime.UtcNow;
        var hash = new string('a', 64);
        _db.Set<AuditEntry>().AddRange(
            AuditEntry.Voided(doc.Id, "doc-pro@x.com", now.AddMinutes(-1)),
            AuditEntry.Viewed(doc.Id, r1.Id, r1.Address, hash, "Chrome", now.AddMinutes(-3)),
            AuditEntry.Signed(doc.Id, r1.Id, r1.Address, hash, "Chrome", now.AddMinutes(-2)));
        await _db.SaveChangesAsync();

        using var tracking = await _client!.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}", _proUserId));

        Assert.Equal(HttpStatusCode.OK, tracking.StatusCode);
        var raw = await tracking.Content.ReadAsStringAsync();
        Assert.DoesNotContain(hash, raw);
        var activity = JsonDocument.Parse(raw).RootElement.GetProperty("activity");
        Assert.Equal(3, activity.GetArrayLength());
        Assert.Equal(["viewed", "signed", "voided"], activity.EnumerateArray().Select(a => a.GetProperty("type").GetString()!).ToArray());
        Assert.Equal("doc-pro@x.com", activity[2].GetProperty("actor").GetString());
        Assert.All(activity.EnumerateArray(), a =>
        {
            Assert.False(string.IsNullOrEmpty(a.GetProperty("at").GetString()));
            Assert.DoesNotContain(a.EnumerateObject(), p => p.Name.Contains("ip", StringComparison.OrdinalIgnoreCase) || p.Name.Contains("hash", StringComparison.OrdinalIgnoreCase));
        });
    }

    [Fact]
    public async Task DocumentAndAuditRoutes_HaveNoUpdateOrDeleteVerb() // US-032-02 AC 1: no endpoint updates or deletes audit rows
    {
        await StartAsync(gateOn: true);
        var endpoints = _factory!.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>().ToList();
        var scoped = endpoints.Where(e =>
        {
            var raw = e.RoutePattern.RawText ?? string.Empty;
            return raw.StartsWith("/api/v1/documents", StringComparison.OrdinalIgnoreCase)
                || raw.StartsWith("/api/v1/sign", StringComparison.OrdinalIgnoreCase)
                || raw.Contains("audit", StringComparison.OrdinalIgnoreCase)
                || raw.Contains("activity", StringComparison.OrdinalIgnoreCase);
        }).ToList();

        Assert.Contains(scoped, e => e.RoutePattern.RawText == "/api/v1/sign/{linkId}");
        Assert.Contains(scoped, e => e.RoutePattern.RawText == "/api/v1/documents");

        var violations = new List<string>();
        foreach (var e in scoped)
        {
            var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods;
            if (methods is null || methods.Any(m => m is not ("GET" or "POST" or "HEAD")))
                violations.Add($"{e.RoutePattern.RawText} [{(methods is null ? "any" : string.Join(",", methods))}]");
        }

        Assert.True(violations.Count == 0, "Audit rows are append-only (US-032-02); routes with a verb beyond GET/POST:\n" + string.Join("\n", violations));
    }

    [Fact]
    public async Task SignRolledBack_LeavesNoSignedAuditRow() // US-032-02 AC 2
    {
        await StartAsync(gateOn: true);
        var (_, doc, recipients) = await CreateDocumentAsync();

        await using (var tx = await _db.Database.BeginTransactionAsync())
        {
            var r1 = await _db.Set<DocumentRecipient>().SingleAsync(r => r.Id == recipients[0].Id);
            r1.Status = DocumentRecipientStatus.Signed;
            r1.SignedAtUtc = DateTime.UtcNow;
            _db.Set<AuditEntry>().Add(AuditEntry.Signed(doc.Id, r1.Id, r1.Address, null, "Chrome", DateTime.UtcNow));
            await _db.SaveChangesAsync();
            await tx.RollbackAsync();
        }
        _db.ChangeTracker.Clear();

        Assert.Equal(0, await _db.Set<AuditEntry>().CountAsync(a => a.DocumentId == doc.Id && a.Type == AuditEntryType.Signed));
        var stored = await _db.Set<DocumentRecipient>().AsNoTracking().SingleAsync(r => r.Id == recipients[0].Id);
        Assert.Equal(DocumentRecipientStatus.Pending, stored.Status);
        Assert.Null(stored.SignedAtUtc);
    }

    [Fact]
    public async Task FailedSignSave_LeavesNoSignedAuditRow() // US-032-02 AC 2: one SaveChangesAsync = one transaction
    {
        await StartAsync(gateOn: true);
        var (_, doc, recipients) = await CreateDocumentAsync();

        var r1 = await _db.Set<DocumentRecipient>().SingleAsync(r => r.Id == recipients[0].Id);
        r1.Status = DocumentRecipientStatus.Signed;
        r1.SignedAtUtc = DateTime.UtcNow;
        _db.Set<AuditEntry>().Add(AuditEntry.Signed(doc.Id, r1.Id, r1.Address, null, "Chrome", DateTime.UtcNow));
        _db.Set<DocumentRecipient>().Add(new DocumentRecipient
        {
            Id = Guid.NewGuid(),
            DocumentId = doc.Id,
            Address = "dup@example.com",
            Order = recipients[1].Order,
            Status = DocumentRecipientStatus.Pending
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => _db.SaveChangesAsync());
        _db.ChangeTracker.Clear();

        Assert.Equal(0, await _db.Set<AuditEntry>().CountAsync(a => a.DocumentId == doc.Id && a.Type == AuditEntryType.Signed));
        var stored = await _db.Set<DocumentRecipient>().AsNoTracking().SingleAsync(r => r.Id == recipients[0].Id);
        Assert.Equal(DocumentRecipientStatus.Pending, stored.Status);
        Assert.Equal(2, await _db.Set<DocumentRecipient>().CountAsync(r => r.DocumentId == doc.Id));
    }

    private HttpRequestMessage SignerReq(string linkId, Guid recipientId, string secret = TestSecret) =>
        Req(HttpMethod.Get, $"/api/v1/sign/{linkId}/sign/{SignerLinkToken.Create(recipientId, Encoding.UTF8.GetBytes(secret))}", null);

    [Fact]
    public async Task Signer_SecondOpensBeforeFirst_Waiting_FirstActive() // AC-031-3
    {
        await StartAsync(gateOn: true);
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var second = await _client!.SendAsync(SignerReq(linkId, recipients[1].Id));
        using var first = await _client.SendAsync(SignerReq(linkId, recipients[0].Id));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var body = await JsonOf(second);
        Assert.Equal("waiting", body.GetProperty("state").GetString());
        Assert.Equal("first", body.GetProperty("waitingFor").GetString());
        Assert.Equal("NDA 2026", body.GetProperty("title").GetString());
        Assert.DoesNotContain("@", body.ToString());
        Assert.Equal("active", (await JsonOf(first)).GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("documentUrl").ValueKind); // AC-C: not my turn
    }

    [Fact]
    public async Task Signer_Active_GetsInlineReadLinkToSourcePdf() // T-031-01-02 AC-A, AC-C
    {
        await StartAsync(gateOn: true);
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var first = await _client!.SendAsync(SignerReq(linkId, recipients[0].Id));
        using var second = await _client.SendAsync(SignerReq(linkId, recipients[1].Id));

        var url = (await JsonOf(first)).GetProperty("documentUrl").GetString()!;
        Assert.Contains("/" + BlobPaths.DocumentSource(doc.Id) + "?", url);
        Assert.Contains("sp=r", url);
        Assert.Contains("rscd=inline", url);
        Assert.Equal(JsonValueKind.Null, (await JsonOf(second)).GetProperty("documentUrl").ValueKind);
    }

    [Fact]
    public async Task Signer_AlreadySigned_ReusedUrlShowsSignedTwice() // EC-031-1
    {
        await StartAsync(gateOn: true);
        var (linkId, _, recipients) = await CreateDocumentAsync();
        var at = new DateTime(2026, 12, 24, 9, 30, 0, DateTimeKind.Utc);
        await _db.Set<DocumentRecipient>().Where(r => r.Id == recipients[0].Id)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, DocumentRecipientStatus.Signed).SetProperty(r => r.SignedAtUtc, at));

        using var one = await _client!.SendAsync(SignerReq(linkId, recipients[0].Id));
        using var two = await _client.SendAsync(SignerReq(linkId, recipients[0].Id));

        var a = await JsonOf(one);
        var b = await JsonOf(two);
        Assert.Equal("signed", a.GetProperty("state").GetString());
        Assert.Equal("signed", b.GetProperty("state").GetString());
        Assert.Equal(a.GetProperty("signedAt").GetString(), b.GetProperty("signedAt").GetString());
        Assert.False(string.IsNullOrEmpty(a.GetProperty("signedAt").GetString()));
        Assert.Equal(JsonValueKind.Null, a.GetProperty("documentUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, b.GetProperty("documentUrl").ValueKind);
    }

    [Fact]
    public async Task Signer_FirstDeclined_BothSignersSeeDeclined() // US-031-04 declined state
    {
        await StartAsync(gateOn: true);
        var (linkId, _, recipients) = await CreateDocumentAsync();
        await _db.Set<DocumentRecipient>().Where(r => r.Id == recipients[0].Id)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.Status, DocumentRecipientStatus.Declined));

        using var first = await _client!.SendAsync(SignerReq(linkId, recipients[0].Id));
        using var second = await _client.SendAsync(SignerReq(linkId, recipients[1].Id));

        Assert.Equal("declined", (await JsonOf(first)).GetProperty("state").GetString());
        Assert.Equal("declined", (await JsonOf(second)).GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, (await JsonOf(first)).GetProperty("documentUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, (await JsonOf(second)).GetProperty("documentUrl").ValueKind);
    }

    [Fact]
    public async Task Signer_VoidedDocument_ShowsVoidedWithSenderName() // EC-031-5 (read side)
    {
        await StartAsync(gateOn: true);
        var (linkId, doc, recipients) = await CreateDocumentAsync();
        await _db.Set<Document>().Where(d => d.Id == doc.Id).ExecuteUpdateAsync(u => u.SetProperty(d => d.Status, DocumentStatus.Voided));

        using var r = await _client!.SendAsync(SignerReq(linkId, recipients[0].Id));

        var body = await JsonOf(r);
        Assert.Equal("voided", body.GetProperty("state").GetString());
        Assert.Equal("Doc User", body.GetProperty("senderName").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("documentUrl").ValueKind);
    }

    [Fact]
    public async Task Signer_BadTokens_Answer404NotFound() // FR-031-4
    {
        await StartAsync(gateOn: true);
        var (linkId, _, recipients) = await CreateDocumentAsync();

        using var randomId = await _client!.SendAsync(SignerReq(linkId, Guid.NewGuid()));
        using var wrongKey = await _client.SendAsync(SignerReq(linkId, recipients[0].Id, "another-secret"));
        using var shortToken = await _client.SendAsync(Req(HttpMethod.Get, $"/api/v1/sign/{linkId}/sign/{new string('a', 20)}", null));

        foreach (var r in new[] { randomId, wrongKey, shortToken })
        {
            Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
            Assert.Equal("NOT_FOUND", (await JsonOf(r)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task Signer_Get_WritesOneViewedRowForThatRecipient() // T-032-01 contract
    {
        await StartAsync(gateOn: true);
        var (linkId, doc, recipients) = await CreateDocumentAsync();

        using var r = await _client!.SendAsync(SignerReq(linkId, recipients[1].Id));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var rows = await _db.Set<AuditEntry>().AsNoTracking().Where(e => e.DocumentId == doc.Id && e.Type == AuditEntryType.Viewed).ToListAsync();
        var row = Assert.Single(rows);
        Assert.Equal(recipients[1].Address, row.ActorEmail);
        Assert.Equal(AuditEntry.RecipientMeta(recipients[1].Id), row.MetaJson);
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
