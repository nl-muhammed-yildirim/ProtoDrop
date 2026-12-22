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
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-026-01 (AC-026-1/2/3/5, EC-026-4, FR-026-4/6): the anonymous submission draft and finalize over a real host, SQL 2022 and Azurite.
/// Fresh containers per fact (cold FlagsCache); the host starts after the feature.collect gate row is set.
/// </summary>
public class CollectionSubmissionEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";
    private const long Gb = 1_073_741_824L;

    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    private WaDbContext _db = null!;
    private BlobServiceClient _svc = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Collection _collection = null!;

    public async Task InitializeAsync()
    {
        _azurite = new AzuriteBuilder("mcr.microsoft.com/azure-storage/azurite:3.37.0").Build();
        await _azurite.StartAsync();
        var port = _azurite.GetMappedPublicPort(AzuriteBuilder.BlobPort);
        var accountUrl = new Uri($"http://127.0.0.1:{port}/{AzuriteBuilder.AccountName}");
        Environment.SetEnvironmentVariable("Wa__Blob__AccountUrl", accountUrl.ToString());
        Environment.SetEnvironmentVariable("Wa__Blob__AccountKey", AzuriteBuilder.AccountKey);
        Environment.SetEnvironmentVariable("Wa__Jwt__Secret", TestSecret);
        Environment.SetEnvironmentVariable("Wa__Url__Public", "http://localhost:5173");

        _svc = new BlobServiceClient(accountUrl, new StorageSharedKeyCredential(AzuriteBuilder.AccountName, AzuriteBuilder.AccountKey));
        await _svc.GetBlobContainerClient(BlobPaths.StagingContainer).CreateIfNotExistsAsync();
        await _svc.GetBlobContainerClient(BlobPaths.CollectionsContainer).CreateIfNotExistsAsync();

        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        var planId = await _db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.Id).FirstAsync();
        var ownerId = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = ownerId, Email = "collector@x.com", DisplayName = "Ana", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        _collection = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = ownerId,
            Title = "Client onboarding",
            LinkId = "abcd2345",
            Status = CollectionStatus.Open,
            CreatedAtUtc = DateTime.UtcNow,
            RequireName = true,
            RequireEmail = false,
            RequireFiles = true
        };
        _db.Set<Collection>().Add(_collection);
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

    /// <summary>Starts the host AFTER the gate row is set (the FlagsCache is cold per fact).</summary>
    private async Task StartAsync(bool gateOn = true)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Collect);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private Task<HttpResponseMessage> PostAsync(string path, string json, string? idempotencyKey = null, string? ip = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        if (idempotencyKey is not null) request.Headers.Add("Idempotency-Key", idempotencyKey);
        if (ip is not null) request.Headers.Add("X-Real-IP", ip); // the rate limiter's default RealIpHeader
        return _client!.SendAsync(request);
    }

    private Task<HttpResponseMessage> DraftAsync(params (string Name, long Size)[] files) =>
        PostAsync($"/api/v1/public/collections/{_collection.LinkId}/submissions/draft",
            JsonSerializer.Serialize(new { files = files.Select(f => new { name = f.Name, sizeBytes = f.Size, contentType = "text/plain" }) }));

    private Task<HttpResponseMessage> FinalizeAsync(string draftId, string? name, string? email, IEnumerable<(string FileId, string Name, long Size)> files, string? key = null) =>
        PostAsync($"/api/v1/public/collections/{_collection.LinkId}/submissions/draft/{draftId}/finalize",
            JsonSerializer.Serialize(new { senderName = name, senderEmail = email, files = files.Select(f => new { fileId = f.FileId, name = f.Name, sizeBytes = f.Size, contentType = "text/plain", retries = 0 }) }),
            key);

    /// <summary>Stages bytes at the canonical staging row; the blob name inside the container is everything after the first path segment.</summary>
    private async Task StageAsync(string draftId, string fileId, byte[] bytes)
    {
        var path = BlobPaths.StagingFile(Guid.Parse(draftId), Guid.Parse(fileId));
        var cut = path.IndexOf('/');
        using var ms = new MemoryStream(bytes);
        await _svc.GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(ms, true, default);
    }

    /// <summary>Drafts, stages and finalizes one submission of <paramref name="payloads"/>; returns the finalize response.</summary>
    private async Task<HttpResponseMessage> SubmitAsync(string? name, string? email, params byte[][] payloads)
    {
        using var draft = await DraftAsync(payloads.Select((p, i) => ($"f{i}.txt", (long)p.Length)).ToArray());
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var body = await JsonOf(draft);
        var draftId = body.GetProperty("draftId").GetString()!;
        var files = new List<(string, string, long)>();
        for (var i = 0; i < payloads.Length; i++)
        {
            var fileId = body.GetProperty("files")[i].GetProperty("fileId").GetString()!;
            await StageAsync(draftId, fileId, payloads[i]);
            files.Add((fileId, $"f{i}.txt", payloads[i].Length));
        }
        return await FinalizeAsync(draftId, name, email, files, $"submission-{draftId}");
    }

    /// <summary>D-37: inserts <paramref name="n"/> stored entries for the collection straight into the database.</summary>
    private async Task SeedEntriesAsync(int n)
    {
        for (var i = 0; i < n; i++)
            _db.Set<CollectionEntry>().Add(new CollectionEntry { Id = Guid.NewGuid(), CollectionId = _collection.Id, SizeBytes = 1, FileCount = 1, Status = CollectionEntryStatus.Received, CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private Task<int> EntryCountAsync() => _db.Set<CollectionEntry>().AsNoTracking().CountAsync();

    /// <summary>US-068-03: rewrites the collection owner's identity; call before <see cref="StartAsync"/>.</summary>
    private Task SetOwnerAsync(string displayName, string email, DateTime? deletedAtUtc = null) =>
        _db.Set<AppUser>().Where(u => u.Id == _collection.OwnerAppUserId).ExecuteUpdateAsync(s => s
            .SetProperty(u => u.DisplayName, displayName)
            .SetProperty(u => u.Email, email)
            .SetProperty(u => u.DeletedAtUtc, deletedAtUtc));

    /// <summary>US-068-03: the raw bodies of the public GET and of a finalize; asserts that both succeed.</summary>
    private async Task<(string Get, string Finalize)> PublicBodiesAsync()
    {
        using var get = await _client!.GetAsync($"/api/v1/public/collections/{_collection.LinkId}");
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var submitted = await SubmitAsync("Bo", "bo@example.com", [1, 2]);
        Assert.Equal(HttpStatusCode.Created, submitted.StatusCode);
        return (await get.Content.ReadAsStringAsync(), await submitted.Content.ReadAsStringAsync());
    }

    /// <summary>US-026-02: sets the collection's required contributor fields; call before <see cref="StartAsync"/>.</summary>
    private async Task SetFieldSetupAsync(bool requireName, bool requireEmail)
    {
        _collection.RequireName = requireName;
        _collection.RequireEmail = requireEmail;
        await _db.SaveChangesAsync();
    }

    /// <summary>Finalizes a draft that was never created: validation must refuse before any blob is touched.</summary>
    private Task<HttpResponseMessage> FinalizeUnstagedAsync(string? name, string? email) =>
        FinalizeAsync(Guid.NewGuid().ToString("n"), name, email, [(Guid.NewGuid().ToString("n"), "a.txt", 1)]);

    private async Task AssertValidationOnAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal(field, body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await EntryCountAsync());
    }

    [Fact]
    public async Task RequiresNameAndEmail_ValidEmail_EntryStoredWithBoth() // US-026-02 AC 1
    {
        await SetFieldSetupAsync(true, true);
        await StartAsync();

        using var response = await SubmitAsync("Bo", " Bo@Example.COM ", [1]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync();
        Assert.Equal("Bo", entry.SenderName);
        Assert.Equal("bo@example.com", entry.SenderEmail);
    }

    [Fact]
    public async Task RequiresOnlyName_NoEmail_EntryStored_EventHasNoSenderEmail() // US-026-02 AC 2, EC-026-1
    {
        await StartAsync();

        using var response = await SubmitAsync("Bo", null, [1]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync();
        Assert.Null(entry.SenderEmail);
        var envelope = Assert.Single(_factory!.Publisher.Published);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("senderEmail").ValueKind);
    }

    [Fact]
    public async Task CustomName_OnGetAndFinalize_WithDueAt_NoEmail() // US-068-03 AC-068-3.1, AC-068-3.2
    {
        var due = new DateTime(2031, 1, 31, 22, 59, 59, DateTimeKind.Utc);
        _collection.DueAtUtc = due;
        await _db.SaveChangesAsync();
        await SetOwnerAsync("Ana Kaya", "priya.k@x.com");
        await StartAsync();

        var (get, finalized) = await PublicBodiesAsync();

        using var getDoc = JsonDocument.Parse(get);
        using var finalDoc = JsonDocument.Parse(finalized);
        Assert.Equal("Ana Kaya", getDoc.RootElement.GetProperty("collectorName").GetString());
        Assert.Equal("Ana Kaya", finalDoc.RootElement.GetProperty("collectorName").GetString());
        Assert.Equal(due, getDoc.RootElement.GetProperty("dueAt").GetDateTimeOffset().UtcDateTime);
        foreach (var body in new[] { get, finalized })
        {
            Assert.DoesNotContain("@", body);
            Assert.DoesNotContain("priya.k", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task EmailDerivedName_NullOnGetAndFinalize() // US-068-03 D-34
    {
        await SetOwnerAsync("Priya.K", "priya.k@x.com");
        await StartAsync();

        var (get, finalized) = await PublicBodiesAsync();

        using var getDoc = JsonDocument.Parse(get);
        using var finalDoc = JsonDocument.Parse(finalized);
        Assert.Equal(JsonValueKind.Null, getDoc.RootElement.GetProperty("collectorName").ValueKind);
        Assert.Equal(JsonValueKind.Null, finalDoc.RootElement.GetProperty("collectorName").ValueKind);
        foreach (var body in new[] { get, finalized })
        {
            Assert.DoesNotContain("@", body);
            Assert.DoesNotContain("priya.k", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task DeletedOwner_NameNull_PageAndSubmitStillWork() // US-068-03 AC-068-3.3
    {
        await SetOwnerAsync("Ana Kaya", "priya.k@x.com", DateTime.UtcNow);
        await StartAsync();

        var (get, finalized) = await PublicBodiesAsync();

        using var getDoc = JsonDocument.Parse(get);
        using var finalDoc = JsonDocument.Parse(finalized);
        Assert.Equal("Client onboarding", getDoc.RootElement.GetProperty("title").GetString());
        Assert.Equal(JsonValueKind.Null, getDoc.RootElement.GetProperty("collectorName").ValueKind);
        Assert.Equal(JsonValueKind.Null, finalDoc.RootElement.GetProperty("collectorName").ValueKind);
        foreach (var body in new[] { get, finalized })
        {
            Assert.DoesNotContain("Ana Kaya", body);
            Assert.DoesNotContain("@", body);
            Assert.DoesNotContain("priya.k", body, StringComparison.OrdinalIgnoreCase);
        }
        Assert.Equal(1, await EntryCountAsync());
    }

    [Fact]
    public async Task NameRequired_Blank_400OnSenderName_NoEntry()
    {
        await StartAsync();

        using var response = await FinalizeUnstagedAsync("  ", null);

        await AssertValidationOnAsync(response, "senderName");
    }

    [Fact]
    public async Task EmailRequired_Missing_400OnSenderEmail()
    {
        await SetFieldSetupAsync(true, true);
        await StartAsync();

        using var response = await FinalizeUnstagedAsync("Bo", null);

        await AssertValidationOnAsync(response, "senderEmail");
    }

    [Fact]
    public async Task EmailInvalid_400OnSenderEmail_EC026_5()
    {
        await SetFieldSetupAsync(true, true);
        await StartAsync();

        using var response = await FinalizeUnstagedAsync("Bo", "not-an-email");

        await AssertValidationOnAsync(response, "senderEmail");
    }

    [Fact]
    public async Task NameOptional_NotGiven_StoredNull()
    {
        await SetFieldSetupAsync(false, false);
        await StartAsync();

        using var response = await SubmitAsync(null, null, [1]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var entry = await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync();
        Assert.Null(entry.SenderName);
    }

    [Fact]
    public async Task GuestSubmitsTwoFiles_EntryReceived_FilesUnderCollectionsPath() // AC-026-1
    {
        await StartAsync();

        using var response = await SubmitAsync("Bo", "Bo@Example.com", [1, 2, 3], [4, 5]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("received", body.GetProperty("status").GetString());
        Assert.Equal(2, body.GetProperty("fileCount").GetInt32());
        Assert.Equal(5, body.GetProperty("sizeBytes").GetInt64());
        Assert.Equal("Ana", body.GetProperty("collectorName").GetString());

        var entry = await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync();
        Assert.Equal(_collection.Id, entry.CollectionId);
        Assert.Equal(CollectionEntryStatus.Received, entry.Status);
        Assert.Equal("Bo", entry.SenderName);
        Assert.Equal("bo@example.com", entry.SenderEmail);
        Assert.Equal(body.GetProperty("entryId").GetString(), entry.Id.ToString("n"));

        var files = await _db.Set<FileItem>().AsNoTracking().Where(f => f.CollectionEntryId == entry.Id).OrderBy(f => f.SortOrder).ToListAsync();
        Assert.Equal(2, files.Count);
        Assert.All(files, f => Assert.Null(f.TransferId));
        foreach (var file in files)
        {
            var blobRef = await _db.Set<BlobRef>().AsNoTracking().SingleAsync(b => b.Id == file.BlobRefId);
            Assert.Equal(BlobPaths.CollectionEntryFile(_collection.Id, entry.Id, file.Id), blobRef.BlobPath);
            Assert.Equal(1, blobRef.RefCount);
            var cut = blobRef.BlobPath.IndexOf('/');
            var blob = _svc.GetBlobContainerClient(blobRef.BlobPath[..cut]).GetBlobClient(blobRef.BlobPath[(cut + 1)..]);
            Assert.Equal(file.SizeBytes, (await blob.GetPropertiesAsync()).Value.ContentLength);
        }

        var envelope = Assert.Single(_factory!.Publisher.Published);
        Assert.Equal(EventType.CollectionEntryCreated, envelope.Type);
        Assert.Equal(entry.Id.ToString("n"), envelope.PartitionKey);
    }

    [Fact]
    public async Task GuestSubmitsZeroByteFile_EntryReceived_BlobCopied() // EC-001-3
    {
        await StartAsync();

        using var response = await SubmitAsync("Bo", null, Array.Empty<byte>());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("received", body.GetProperty("status").GetString());
        Assert.Equal(1, body.GetProperty("fileCount").GetInt32());
        Assert.Equal(0, body.GetProperty("sizeBytes").GetInt64());
        var blobRef = await _db.Set<BlobRef>().AsNoTracking().SingleAsync();
        var cut = blobRef.BlobPath.IndexOf('/');
        var blob = _svc.GetBlobContainerClient(blobRef.BlobPath[..cut]).GetBlobClient(blobRef.BlobPath[(cut + 1)..]);
        Assert.Equal(0, (await blob.GetPropertiesAsync()).Value.ContentLength);
    }

    [Fact]
    public async Task SamePersonTwice_TwoEntries() // AC-026-2 / US-026-03
    {
        await StartAsync();

        using var first = await SubmitAsync("Bo", "bo@example.com", [1]);
        using var second = await SubmitAsync("Bo", "bo@example.com", [2, 3]);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var firstId = (await JsonOf(first)).GetProperty("entryId").GetString()!;
        var secondId = (await JsonOf(second)).GetProperty("entryId").GetString()!;
        Assert.NotEqual(firstId, secondId);
        Assert.Equal(2, await EntryCountAsync());

        // Independent files: each entry owns its own FileItem, whose blob sits under that entry's path.
        var firstGuid = Guid.Parse(firstId);
        var secondGuid = Guid.Parse(secondId);
        foreach (var (entryId, size) in new[] { (firstGuid, 1L), (secondGuid, 2L) })
        {
            var file = await _db.Set<FileItem>().AsNoTracking().SingleAsync(f => f.CollectionEntryId == entryId);
            Assert.Equal(size, file.SizeBytes);
            var blobRef = await _db.Set<BlobRef>().AsNoTracking().SingleAsync(b => b.Id == file.BlobRefId);
            Assert.Equal(BlobPaths.CollectionEntryFile(_collection.Id, entryId, file.Id), blobRef.BlobPath);
        }

        // One notification event per entry (input for the per-entry collector email).
        var published = _factory!.Publisher.Published;
        Assert.Equal(2, published.Count);
        Assert.All(published, e => Assert.Equal(EventType.CollectionEntryCreated, e.Type));
        Assert.Equal([firstId, secondId], published.Select(e => e.PartitionKey));

        // Independent status: declining the first entry leaves the second Received.
        await _db.Set<CollectionEntry>().Where(e => e.Id == firstGuid).ExecuteUpdateAsync(s => s.SetProperty(e => e.Status, CollectionEntryStatus.Declined));
        Assert.Equal(CollectionEntryStatus.Declined, (await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync(e => e.Id == firstGuid)).Status);
        Assert.Equal(CollectionEntryStatus.Received, (await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync(e => e.Id == secondGuid)).Status);
    }

    [Fact]
    public async Task EntriesCountSeparately_DraftAtOwnerMaxAfterAnEntry_Accepted() // FR-026-4, US-026-03
    {
        await StartAsync();
        using var get = await _client!.GetAsync($"/api/v1/public/collections/{_collection.LinkId}");
        var max = (await JsonOf(get)).GetProperty("limits").GetProperty("maxTransferSize").GetInt64();

        using var first = await SubmitAsync("Bo", "bo@example.com", [1]);
        using var second = await DraftAsync(("big.bin", max)); // the existing entry is not counted against the limit

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
    }

    [Fact]
    public async Task OverOwnerLimit_Draft422_NamesLimit_NoEntry() // AC-026-3
    {
        await StartAsync();
        using var get = await _client!.GetAsync($"/api/v1/public/collections/{_collection.LinkId}");
        var max = (await JsonOf(get)).GetProperty("limits").GetProperty("maxTransferSize").GetInt64();

        using var response = await DraftAsync(("big.bin", max + 1));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("TRANSFER_SIZE_EXCEEDED", body.GetProperty("code").GetString());
        var formatted = (max / (double)Gb).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
        Assert.Contains($"{formatted} GB", body.GetProperty("details").GetString());
        Assert.Equal(0, await EntryCountAsync());
    }

    [Fact]
    public async Task GuestBelowOwnerButAboveFree_DraftAccepted() // FR-026-4: the owner plan, not the guest plan, is the limit
    {
        await StartAsync();

        using var response = await DraftAsync(("six.bin", 6 * Gb));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PastDue_Accepted() // AC-026-5
    {
        _collection.Status = CollectionStatus.PastDue;
        _db.Set<Collection>().Update(_collection);
        await _db.SaveChangesAsync();
        await StartAsync();

        using var response = await SubmitAsync("Bo", null, [1, 2]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("received", (await JsonOf(response)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task PastDue_SubmissionThreeDaysAfterDue_AcceptedAndFlaggedLate() // AC-028-2
    {
        _collection.Status = CollectionStatus.PastDue;
        _collection.DueAtUtc = DateTime.UtcNow.AddDays(-3);
        _db.Set<Collection>().Update(_collection);
        await _db.SaveChangesAsync();
        var dueBefore = await _db.Set<Collection>().AsNoTracking().Where(c => c.Id == _collection.Id).Select(c => c.DueAtUtc).SingleAsync();
        await StartAsync();

        using var response = await SubmitAsync("Bo", null, [1, 2]);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("received", (await JsonOf(response)).GetProperty("status").GetString());
        var after = await _db.Set<Collection>().AsNoTracking().Where(c => c.Id == _collection.Id).Select(c => new { c.DueAtUtc, c.Status }).SingleAsync();
        Assert.Equal(dueBefore, after.DueAtUtc);
        Assert.Equal(CollectionStatus.PastDue, after.Status);

        using var list = await _client!.SendAsync(OwnerGet(_collection.OwnerAppUserId, $"/api/v1/collections/{_collection.Id:n}/entries"));
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var item = Assert.Single((await JsonOf(list)).GetProperty("items").EnumerateArray().ToList());
        Assert.True(item.GetProperty("late").GetBoolean());
        Assert.Equal("received", item.GetProperty("status").GetString());
    }

    private static HttpRequestMessage OwnerGet(Guid userId, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        AddOwnerCookie(request, userId);
        return request;
    }

    private static void AddOwnerCookie(HttpRequestMessage request, Guid userId)
    {
        var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
        var unsigned = $"{userId:N}|{exp}";
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
        request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
    }

    /// <summary>D-37: the owner's storage meter as GET /api/v1/billing/plan reports it.</summary>
    private async Task<(long Used, long Allowed)> PlanStorageAsync()
    {
        using var response = await _client!.SendAsync(OwnerGet(_collection.OwnerAppUserId, "/api/v1/billing/plan"));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var storage = (await JsonOf(response)).GetProperty("storage");
        return (storage.GetProperty("usedBytes").GetInt64(), storage.GetProperty("allowedBytes").GetInt64());
    }

    /// <summary>D-37: one stored entry holding <paramref name="bytes"/> on the owner's meter (rows only, no physical blob); returns the entry id.</summary>
    private async Task<Guid> SeedStoredBytesAsync(long bytes)
    {
        var entryId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var blobId = Guid.NewGuid();
        _db.Set<CollectionEntry>().Add(new CollectionEntry { Id = entryId, CollectionId = _collection.Id, SizeBytes = bytes, FileCount = 1, Status = CollectionEntryStatus.Received, CreatedAtUtc = DateTime.UtcNow });
        _db.Set<BlobRef>().Add(new BlobRef { Id = blobId, BlobPath = BlobPaths.CollectionEntryFile(_collection.Id, entryId, fileId), SizeBytes = bytes, RefCount = 1, CreatedAtUtc = DateTime.UtcNow });
        _db.Set<FileItem>().Add(new FileItem { Id = fileId, CollectionEntryId = entryId, TransferId = null, BlobRefId = blobId, OriginalName = "seed.bin", SizeBytes = bytes, SortOrder = 0 });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return entryId;
    }

    [Fact]
    public async Task Usage_IncludesCollectionBytes_FreedWhenFilesReleased_D37()
    {
        await StartAsync();
        using var first = await SubmitAsync("Bo", null, [1, 2, 3]);
        using var second = await SubmitAsync("Bo", null, [4, 5]);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        var entry1 = Guid.Parse((await JsonOf(first)).GetProperty("entryId").GetString()!);
        var entry2 = Guid.Parse((await JsonOf(second)).GetProperty("entryId").GetString()!);
        Assert.Equal(5, (await PlanStorageAsync()).Used);

        // the owner/admin delete idiom: the BlobRefs drop to RefCount 0
        var entry1Blobs = _db.Set<FileItem>().Where(f => f.CollectionEntryId == entry1).Select(f => f.BlobRefId);
        await _db.Set<BlobRef>().Where(b => entry1Blobs.Contains(b.Id))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.RefCount, 0).SetProperty(b => b.PhysicallyDeletedAtUtc, DateTime.UtcNow.AddHours(24)));
        Assert.Equal(2, (await PlanStorageAsync()).Used);

        // the expiry idiom: the FileItem rows are deleted
        await _db.Set<FileItem>().Where(f => f.CollectionEntryId == entry2).ExecuteDeleteAsync();
        Assert.Equal(0, (await PlanStorageAsync()).Used);
    }

    [Fact]
    public async Task GuestFinalize_OverOwnerQuota_507_NoUsageNumbers_NoEntry_D37()
    {
        await StartAsync();
        var allowed = (await PlanStorageAsync()).Allowed;
        await SeedStoredBytesAsync(allowed - 1);

        using var over = await SubmitAsync("Bo", null, [1, 2]);

        Assert.Equal(HttpStatusCode.InsufficientStorage, over.StatusCode);
        var raw = await over.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(raw).RootElement;
        Assert.Equal("STORAGE_QUOTA_EXCEEDED", body.GetProperty("code").GetString());
        Assert.Equal(507, body.GetProperty("status").GetInt32());
        Assert.Equal("This collection cannot take more files right now.", body.GetProperty("details").GetString());
        Assert.DoesNotContain("GB", raw);
        Assert.DoesNotContain(allowed.ToString(), raw);
        Assert.Equal(1, await EntryCountAsync()); // only the seeded one
        var blobs = new List<string>();
        await foreach (var b in _svc.GetBlobContainerClient(BlobPaths.CollectionsContainer).GetBlobsAsync()) blobs.Add(b.Name);
        Assert.Empty(blobs);

        using var exact = await SubmitAsync("Bo", null, [1]); // exactly at the quota
        Assert.Equal(HttpStatusCode.Created, exact.StatusCode);
        Assert.Equal(2, await EntryCountAsync());
    }

    [Fact]
    public async Task OwnerTransferFinalize_SeesCollectionBytes_507_D37()
    {
        await StartAsync();
        await SeedStoredBytesAsync((await PlanStorageAsync()).Allowed);
        var payload = JsonSerializer.Serialize(new { files = new[] { new { fileId = Guid.NewGuid(), name = "x.txt", sizeBytes = 1L, contentType = "text/plain", retries = 0 } } });
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/transfers/draft/{Guid.NewGuid():N}/finalize")
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString("N"));
        AddOwnerCookie(request, _collection.OwnerAppUserId);

        using var response = await _client!.SendAsync(request);

        Assert.Equal(HttpStatusCode.InsufficientStorage, response.StatusCode);
        Assert.Equal("STORAGE_QUOTA_EXCEEDED", (await JsonOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, await _db.Set<Transfer>().AsNoTracking().CountAsync());
    }

    [Fact]
    public async Task Closed_Draft403()
    {
        _collection.Status = CollectionStatus.Closed;
        _db.Set<Collection>().Update(_collection);
        await _db.SaveChangesAsync();
        await StartAsync();

        using var response = await DraftAsync(("a.txt", 1));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("FORBIDDEN", (await JsonOf(response)).GetProperty("code").GetString());
        Assert.Equal(0, await EntryCountAsync());
    }

    [Fact]
    public async Task ClosedBetweenDraftAndFinalize_201Declined_EntryKept() // EC-026-2
    {
        _collection.Status = CollectionStatus.PastDue;
        _db.Set<Collection>().Update(_collection);
        await _db.SaveChangesAsync();
        await StartAsync();

        using var draft = await DraftAsync(("a.txt", 2));
        Assert.Equal(HttpStatusCode.Created, draft.StatusCode);
        var body = await JsonOf(draft);
        var draftId = body.GetProperty("draftId").GetString()!;
        var fileId = body.GetProperty("files")[0].GetProperty("fileId").GetString()!;
        await StageAsync(draftId, fileId, [1, 2]);
        await _db.Set<Collection>().Where(c => c.Id == _collection.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Status, CollectionStatus.Closed).SetProperty(c => c.ClosedAtUtc, (DateTime?)DateTime.UtcNow));

        using var response = await FinalizeAsync(draftId, "Bo", null, [(fileId, "a.txt", 2)], $"submission-{draftId}");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("declined", (await JsonOf(response)).GetProperty("status").GetString());
        var entry = await _db.Set<CollectionEntry>().AsNoTracking().SingleAsync();
        Assert.Equal(CollectionEntryStatus.Declined, entry.Status);
        Assert.Equal(1, await _db.Set<FileItem>().AsNoTracking().CountAsync(f => f.CollectionEntryId == entry.Id));
        Assert.Equal(CollectionStatus.Closed, await _db.Set<Collection>().AsNoTracking().Where(c => c.Id == _collection.Id).Select(c => c.Status).SingleAsync());
    }

    [Fact]
    public async Task DraftOnly_NoEntryRow() // EC-026-4
    {
        await StartAsync();

        using var response = await DraftAsync(("a.txt", 1), ("b.txt", 2));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(2, (await JsonOf(response)).GetProperty("files").GetArrayLength());
        Assert.Equal(0, await EntryCountAsync());
        Assert.Equal(0, await _db.Set<FileItem>().CountAsync(f => f.CollectionEntryId != null));
    }

    [Fact]
    public async Task GateOff_404FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var response = await DraftAsync(("a.txt", 1));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task UnknownLink_Draft404()
    {
        await StartAsync();

        using var response = await PostAsync("/api/v1/public/collections/zzzzzzzz/submissions/draft", "{\"files\":[]}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task FinalizeReplay_SameKey_OneEntry()
    {
        await StartAsync();
        using var draft = await DraftAsync(("a.txt", 2));
        var body = await JsonOf(draft);
        var draftId = body.GetProperty("draftId").GetString()!;
        var fileId = body.GetProperty("files")[0].GetProperty("fileId").GetString()!;
        await StageAsync(draftId, fileId, [1, 2]);

        using var first = await FinalizeAsync(draftId, "Bo", null, [(fileId, "a.txt", 2)], $"submission-{draftId}");
        using var replay = await FinalizeAsync(draftId, "Bo", null, [(fileId, "a.txt", 2)], $"submission-{draftId}");

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.Equal((await JsonOf(first)).GetProperty("entryId").GetString(), (await JsonOf(replay)).GetProperty("entryId").GetString());
        Assert.Equal(1, await EntryCountAsync());
    }

    [Fact]
    public async Task FinalizeWithNoFiles_FilesRequired_400OnFilesField()
    {
        await StartAsync();

        using var response = await FinalizeAsync(Guid.NewGuid().ToString("n"), "Bo", null, []);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("VALIDATION", body.GetProperty("code").GetString());
        Assert.Equal("files", body.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Equal(0, await EntryCountAsync());
    }

    [Fact]
    public async Task Schema_FileItemParentCheck() // FR-026-6: a file with no parent, or with two, is refused by the database
    {
        await StartAsync();
        var blobRefId = Guid.NewGuid();
        await _db.Database.ExecuteSqlRawAsync(
            "INSERT INTO BlobRef (Id, BlobPath, SizeBytes, RefCount, CreatedAtUtc) VALUES ({0}, 'collections/x', 1, 1, SYSUTCDATETIME())", blobRefId);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => _db.Database.ExecuteSqlRawAsync(
            "INSERT INTO FileItem (Id, TransferId, CollectionEntryId, BlobRefId, OriginalName, SizeBytes, SortOrder) VALUES ({0}, NULL, NULL, {1}, 'x', 1, 0)",
            Guid.NewGuid(), blobRefId));

        Assert.Contains("CK_FileItem_Parent", ex.ToString());
    }

    [Fact]
    public async Task Schema_FileItemParentCheck_BothParentsSet_Refused() // FR-026-6: exactly one parent
    {
        await StartAsync();
        var transfer = new Transfer
        {
            Id = Guid.NewGuid(),
            LinkId = "zz112233",
            Status = 0,
            ExpiresAtUtc = DateTime.UtcNow.AddDays(1),
            TotalBytes = 1,
            FileCount = 1,
            SenderName = "Guest",
            MaxDownloads = 1,
            CreatedAtUtc = DateTime.UtcNow
        };
        var entry = new CollectionEntry { Id = Guid.NewGuid(), CollectionId = _collection.Id, SizeBytes = 1, FileCount = 1, Status = CollectionEntryStatus.Received, CreatedAtUtc = DateTime.UtcNow };
        var blobRefId = Guid.NewGuid();
        _db.Set<Transfer>().Add(transfer);
        _db.Set<CollectionEntry>().Add(entry);
        await _db.SaveChangesAsync();
        await _db.Database.ExecuteSqlRawAsync(
            "INSERT INTO BlobRef (Id, BlobPath, SizeBytes, RefCount, CreatedAtUtc) VALUES ({0}, 'collections/y', 1, 1, SYSUTCDATETIME())", blobRefId);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => _db.Database.ExecuteSqlRawAsync(
            "INSERT INTO FileItem (Id, TransferId, CollectionEntryId, BlobRefId, OriginalName, SizeBytes, SortOrder) VALUES ({0}, {1}, {2}, {3}, 'x', 1, 0)",
            Guid.NewGuid(), transfer.Id, entry.Id, blobRefId));

        Assert.Contains("CK_FileItem_Parent", ex.ToString());
    }

    [Fact]
    public async Task Cap_Entry200Finalizes_Entry201Rejected409CollectionFull() // D-37
    {
        await StartAsync();
        await SeedEntriesAsync(Collection.MaxEntries - 1);

        using var last = await SubmitAsync("Bo", null, [1]);
        Assert.Equal(HttpStatusCode.Created, last.StatusCode);
        Assert.Equal(Collection.MaxEntries, await EntryCountAsync());

        using var draft = await DraftAsync(("a.txt", 1));
        await AssertFullAsync(draft);

        using var finalize = await FinalizeUnstagedAsync("Bo", null);
        await AssertFullAsync(finalize);
        Assert.Equal(Collection.MaxEntries, await EntryCountAsync());
    }

    [Fact]
    public async Task FullCollection_Draft409_NoUploadUrls() // D-37
    {
        await StartAsync();
        await SeedEntriesAsync(Collection.MaxEntries);

        using var draft = await DraftAsync(("a.txt", 1));

        var body = await AssertFullAsync(draft);
        Assert.False(body.TryGetProperty("files", out _));
    }

    [Fact]
    public async Task LastSlot_TwoFinalizesRace_OneWins() // D-37
    {
        await StartAsync();
        await SeedEntriesAsync(Collection.MaxEntries - 1);
        var staged = new List<(string DraftId, string FileId)>();
        for (var i = 0; i < 2; i++)
        {
            using var draft = await DraftAsync(("a.txt", 1));
            var body = await JsonOf(draft);
            var draftId = body.GetProperty("draftId").GetString()!;
            var fileId = body.GetProperty("files")[0].GetProperty("fileId").GetString()!;
            await StageAsync(draftId, fileId, [1]);
            staged.Add((draftId, fileId));
        }

        var responses = await Task.WhenAll(staged.Select(s => FinalizeAsync(s.DraftId, "Bo", null, [(s.FileId, "a.txt", 1)], $"submission-{s.DraftId}")));

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order().ToArray());
        Assert.Equal(Collection.MaxEntries, await EntryCountAsync());
        var winner = responses.Single(r => r.StatusCode == HttpStatusCode.Created);
        var loser = responses.Single(r => r.StatusCode == HttpStatusCode.Conflict);
        await AssertFullAsync(loser);
        var winnerEntryId = (await JsonOf(winner)).GetProperty("entryId").GetString()!;
        var blobs = new List<string>();
        await foreach (var b in _svc.GetBlobContainerClient(BlobPaths.CollectionsContainer).GetBlobsAsync()) blobs.Add(b.Name);
        var only = Assert.Single(blobs);
        Assert.Contains(winnerEntryId, only);
        foreach (var r in responses) r.Dispose();
    }

    [Fact]
    public async Task SubmissionStore_ConcurrentSaveForLastSlot_ExactlyOneTrue() // D-37: the lock path, deterministically
    {
        await StartAsync();
        await SeedEntriesAsync(Collection.MaxEntries - 1);
        var store = new SubmissionStore(_factory!.Services.GetRequiredService<IDbContextFactory<WaDbContext>>());
        CollectionEntry NewEntry() => new() { Id = Guid.NewGuid(), CollectionId = _collection.Id, SizeBytes = 1, FileCount = 0, Status = CollectionEntryStatus.Received, CreatedAtUtc = DateTime.UtcNow };

        var results = await Task.WhenAll(
            Task.Run(() => store.SaveEntryAsync(NewEntry(), [], [], Collection.MaxEntries, default)),
            Task.Run(() => store.SaveEntryAsync(NewEntry(), [], [], Collection.MaxEntries, default)));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(Collection.MaxEntries, await EntryCountAsync());
    }

    [Fact]
    public async Task PublicGet_FullFlag_FalseBelowCap_TrueAtCap() // D-37
    {
        await StartAsync();
        await SeedEntriesAsync(Collection.MaxEntries - 1);

        using var below = await _client!.GetAsync($"/api/v1/public/collections/{_collection.LinkId}");
        Assert.False((await JsonOf(below)).GetProperty("full").GetBoolean());

        await SeedEntriesAsync(1);
        using var atCap = await _client.GetAsync($"/api/v1/public/collections/{_collection.LinkId}");
        Assert.True((await JsonOf(atCap)).GetProperty("full").GetBoolean());
    }

    [Fact]
    public async Task DraftRateLimit_EleventhInAMinute_429ProblemJson() // D-37, TA-9.5
    {
        await StartAsync();
        var path = $"/api/v1/public/collections/{_collection.LinkId}/submissions/draft";
        const string json = "{\"files\":[{\"name\":\"a.txt\",\"sizeBytes\":1,\"contentType\":\"text/plain\"}]}";

        for (var i = 0; i < 10; i++)
        {
            using var ok = await PostAsync(path, json, ip: "203.0.113.10");
            Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        }

        using var limited = await PostAsync(path, json, ip: "203.0.113.10");
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var body = await JsonOf(limited);
        Assert.Equal("RATE_LIMITED", body.GetProperty("code").GetString());
        Assert.Equal(429, body.GetProperty("status").GetInt32());
        Assert.Contains("10", body.GetProperty("details").GetString());
        Assert.True(limited.Headers.Contains("Retry-After"));

        using var otherIp = await PostAsync(path, json, ip: "203.0.113.11");
        Assert.Equal(HttpStatusCode.Created, otherIp.StatusCode);
    }

    private static async Task<JsonElement> AssertFullAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var body = await JsonOf(response);
        Assert.Equal("COLLECTION_FULL", body.GetProperty("code").GetString());
        Assert.Equal(409, body.GetProperty("status").GetInt32());
        return body;
    }

    [Fact]
    public async Task PublicGet_ExposesOwnerLimits() // FR-026-4
    {
        await StartAsync();

        using var response = await _client!.GetAsync($"/api/v1/public/collections/{_collection.LinkId}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var limits = (await JsonOf(response)).GetProperty("limits");
        Assert.True(limits.GetProperty("maxTransferSize").GetInt64() > 5 * Gb); // a Pro owner, not the Free guest plan
        Assert.True(limits.GetProperty("maxSingleFile").GetInt64() > 0);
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
