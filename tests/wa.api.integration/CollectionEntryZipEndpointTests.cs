using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Azure.Storage;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Azurite;
using Testcontainers.MsSql;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.UseCases.Collections;
using wa.domain;
using wa.infrastructure.Persistence;

namespace wa.api.integration;

/// <summary>
/// US-027-02 (FR-027-2, AC-027-2, EC-027-1): GET /api/v1/collections/{id}/entries/{entryId}/download-all-url over a real host.
/// Fresh Azurite + SQL 2022 per fact. The host never runs real f-zip (no ProjectReference to wa.workers): the zip blob is
/// uploaded by the test, and the data half (which files, which order) is pinned through the shared source port.
/// </summary>
public class CollectionEntryZipEndpointTests : IAsyncLifetime
{
    private const string TestSecret = "test-jwt-secret";

    private AzuriteContainer _azurite = null!;
    private MsSqlContainer _sql = null!;
    private WaDbContext _db = null!;
    private BlobServiceClient _svc = null!;
    private TestFactory? _factory;
    private HttpClient? _client;
    private Guid _proUserId;
    private Guid _otherProUserId;
    private Guid _freeUserId;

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

        _sql = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
        await _sql.StartAsync();
        var connString = _sql.GetConnectionString();
        Environment.SetEnvironmentVariable("ConnectionStrings__WaDb", connString);

        _db = new WaDbContext(new DbContextOptionsBuilder<WaDbContext>().UseSqlServer(connString).Options);
        await _db.Database.MigrateAsync();

        _svc = new BlobServiceClient(accountUrl, new StorageSharedKeyCredential(AzuriteBuilder.AccountName, AzuriteBuilder.AccountKey));
        await _svc.GetBlobContainerClient(BlobPaths.CollectionsContainer).CreateIfNotExistsAsync();

        _proUserId = await SeedUserAsync("pro", "zip-pro@x.com");
        _otherProUserId = await SeedUserAsync("pro", "zip-other@x.com");
        _freeUserId = await SeedUserAsync(Plan.DefaultCode, "zip-free@x.com");
    }

    public async Task DisposeAsync()
    {
        _client?.Dispose();
        if (_factory is not null) await _factory.DisposeAsync();
        await _db.DisposeAsync();
        await _sql.DisposeAsync();
        await _azurite.DisposeAsync();
    }

    private async Task<Guid> SeedUserAsync(string planCode, string email)
    {
        var planId = await _db.Set<Plan>().Where(p => p.Code == planCode).Select(p => p.Id).FirstAsync();
        var id = Guid.NewGuid();
        _db.Set<AppUser>().Add(new AppUser { Id = id, Email = email, DisplayName = "Zip User", PlanId = planId, Theme = "system", CreatedAtUtc = DateTime.UtcNow });
        await _db.SaveChangesAsync();
        return id;
    }

    private async Task StartAsync(bool gateOn)
    {
        var flag = await _db.Set<FeatureFlag>().FirstAsync(f => f.Key == FeatureGates.Collect);
        flag.Value = gateOn ? "true" : "false";
        await _db.SaveChangesAsync();
        _factory = new TestFactory();
        _client = _factory.CreateClient();
    }

    private async Task<Guid> SeedCollectionAsync(Guid ownerId, string linkId, byte status = CollectionStatus.Open)
    {
        var c = new Collection
        {
            Id = Guid.NewGuid(),
            OwnerAppUserId = ownerId,
            Title = "Client onboarding",
            LinkId = linkId,
            Status = status,
            CreatedAtUtc = DateTime.UtcNow,
            RequireName = true,
            RequireEmail = false,
            RequireFiles = false
        };
        _db.Set<Collection>().Add(c);
        await _db.SaveChangesAsync();
        return c.Id;
    }

    private async Task<Guid> SeedEntryAsync(Guid collectionId)
    {
        var e = new CollectionEntry
        {
            Id = Guid.NewGuid(),
            CollectionId = collectionId,
            SenderName = "Maria",
            SenderEmail = "maria@x.com",
            FileCount = 0,
            SizeBytes = 0,
            Status = CollectionEntryStatus.Received,
            CreatedAtUtc = DateTime.UtcNow.AddHours(-1)
        };
        _db.Set<CollectionEntry>().Add(e);
        await _db.SaveChangesAsync();
        return e.Id;
    }

    /// <summary>Seeds the entry's files (DB rows only, no blob bytes): BlobRef + FileItem with CollectionEntryId set and TransferId null.</summary>
    private async Task SeedEntryFilesAsync(Guid collectionId, Guid entryId, params (string Name, long Size, int SortOrder)[] files)
    {
        foreach (var (name, size, sortOrder) in files)
        {
            var fileId = Guid.NewGuid();
            var blobRef = new BlobRef
            {
                Id = Guid.NewGuid(),
                BlobPath = BlobPaths.CollectionEntryFile(collectionId, entryId, fileId),
                SizeBytes = size,
                RefCount = 1,
                CreatedAtUtc = DateTime.UtcNow
            };
            _db.Set<BlobRef>().Add(blobRef);
            _db.Set<FileItem>().Add(new FileItem
            {
                Id = fileId,
                TransferId = null,
                CollectionEntryId = entryId,
                BlobRefId = blobRef.Id,
                OriginalName = name,
                SizeBytes = size,
                ContentType = "application/octet-stream",
                SortOrder = sortOrder
            });
        }

        var entry = await _db.Set<CollectionEntry>().FirstAsync(e => e.Id == entryId);
        entry.FileCount = files.Length;
        entry.SizeBytes = files.Sum(f => f.Size);
        await _db.SaveChangesAsync();
    }

    /// <summary>Uploads zip bytes to the canonical entry-zip path (TA-3.5), the way f-zip would.</summary>
    private async Task UploadEntryZipAsync(Guid collectionId, Guid entryId, byte[] bytes)
    {
        var path = BlobPaths.CollectionEntryZip(collectionId, entryId);
        var cut = path.IndexOf('/');
        using var stream = new MemoryStream(bytes);
        await _svc.GetBlobContainerClient(path[..cut]).GetBlobClient(path[(cut + 1)..]).UploadAsync(stream, overwrite: true);
    }

    private static HttpRequestMessage Get(Guid? userId, string path)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (userId is { } id)
        {
            var exp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + 300;
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(TestSecret));
            var unsigned = $"{id:N}|{exp}";
            var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(unsigned)));
            request.Headers.Add("Cookie", $"wa.session={Convert.ToBase64String(Encoding.UTF8.GetBytes($"{unsigned}|{sig}"))}");
        }
        return request;
    }

    private static string ZipPath(Guid collectionId, Guid entryId) => $"/api/v1/collections/{collectionId:N}/entries/{entryId:N}/download-all-url";

    private static async Task<JsonElement> JsonOf(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static string[] Keys(JsonElement body) => body.EnumerateObject().Select(p => p.Name).Order().ToArray();

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request) => await _client!.SendAsync(request);

    [Fact]
    public async Task ThreeFiles_FirstRequest202_ThenCachedZip200_StreamsExactBytes() // AC-027-2
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid);
        await SeedEntryFilesAsync(cid, eid, ("a.pdf", 10, 0), ("a.pdf", 20, 1), ("b.txt", 30, 2));

        using var first = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        var firstBody = await JsonOf(first);
        Assert.Equal(["pollAfterSec"], Keys(firstBody));
        Assert.Equal(2, firstBody.GetProperty("pollAfterSec").GetInt32());

        var zipBytes = Enumerable.Range(0, 4096).Select(i => (byte)(i % 251)).ToArray();
        await UploadEntryZipAsync(cid, eid, zipBytes);

        Uri? minted = null;
        for (var i = 0; i < 2; i++) // second and third GET: the cache hit is stable
        {
            using var hit = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));
            Assert.Equal(HttpStatusCode.OK, hit.StatusCode);
            var body = await JsonOf(hit);
            Assert.Equal(["url"], Keys(body));
            minted = new Uri(body.GetProperty("url").GetString()!);
        }

        Assert.Contains($"/collections/{cid:N}/entries/{eid:N}/all.zip", minted!.AbsolutePath);
        using var sas = new HttpClient();
        using var stream = await sas.GetAsync(StreamUrl(minted));
        Assert.Equal(HttpStatusCode.OK, stream.StatusCode);
        Assert.Equal(zipBytes, await stream.Content.ReadAsByteArrayAsync());
        Assert.True(stream.Content.Headers.TryGetValues("Content-Disposition", out var cd));
        var disposition = string.Join(",", cd!);
        Assert.StartsWith("attachment", disposition);
        Assert.Contains("filename*=UTF-8''all.zip", disposition);
    }

    [Fact]
    public async Task ZipSource_ReturnsExactlyThatEntrysFiles_InSortOrder() // AC-027-2 data half
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var a = await SeedEntryAsync(cid);
        var b = await SeedEntryAsync(cid);
        await SeedEntryFilesAsync(cid, a, ("third.txt", 3, 2), ("first.txt", 1, 0), ("second.txt", 2, 1));
        await SeedEntryFilesAsync(cid, b, ("other1.txt", 5, 0), ("other2.txt", 6, 1));

        var source = _factory!.Services.GetRequiredService<ICollectionEntryZipSource>();
        var result = await source.GetAsync(cid, a, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(_proUserId, result.OwnerAppUserId);
        Assert.Equal("pro", result.OwnerPlanCode);
        Assert.Equal(["first.txt", "second.txt", "third.txt"], result.Files.Select(f => f.Name).ToArray());
        Assert.Null(await source.GetAsync(Guid.NewGuid(), a, CancellationToken.None));
    }

    [Fact]
    public async Task SingleFileEntry_IsZippable_202() // EC-027-1
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid);
        await SeedEntryFilesAsync(cid, eid, ("empty.txt", 0, 0));

        using var response = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task ClosedCollection_ZipStillWorks() // US-028-03: closed is not deleted
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345", CollectionStatus.Closed);
        var eid = await SeedEntryAsync(cid);
        await SeedEntryFilesAsync(cid, eid, ("a.pdf", 10, 0));

        using var first = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));
        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);

        await UploadEntryZipAsync(cid, eid, Enumerable.Range(0, 512).Select(i => (byte)(i % 251)).ToArray());
        using var hit = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));

        Assert.Equal(HttpStatusCode.OK, hit.StatusCode);
        Assert.Equal(["url"], Keys(await JsonOf(hit)));
    }

    [Fact]
    public async Task ZeroFileEntry_NotFound()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid);

        using var response = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task OverOwnerPlanCap_422_TransferSizeExceeded()
    {
        await StartAsync(gateOn: true);
        long cap;
        using (var scope = _factory!.Services.CreateScope())
        {
            var limits = await scope.ServiceProvider.GetRequiredService<ILimitsProvider>().Resolve(Plan.DefaultCode, CancellationToken.None);
            Assert.False(limits.IsMaxZipSizeInfinite());
            cap = limits.MaxZipSize;
        }

        var cid = await SeedCollectionAsync(_freeUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid);
        await SeedEntryFilesAsync(cid, eid, ("huge.bin", cap + 1, 0));

        using var response = await SendAsync(Get(_freeUserId, ZipPath(cid, eid)));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("TRANSFER_SIZE_EXCEEDED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task ForeignUnknownMalformedAndCrossCollection_AllNotFound()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var otherCid = await SeedCollectionAsync(_proUserId, "abcd2346");
        var foreignCid = await SeedCollectionAsync(_otherProUserId, "abcd2347");
        var eid = await SeedEntryAsync(cid);
        var foreignEid = await SeedEntryAsync(foreignCid);
        var crossEid = await SeedEntryAsync(otherCid);
        foreach (var (c, e) in new[] { (cid, eid), (foreignCid, foreignEid), (otherCid, crossEid) })
            await SeedEntryFilesAsync(c, e, ("a.txt", 1, 0));

        var paths = new[]
        {
            ZipPath(foreignCid, foreignEid),
            ZipPath(Guid.NewGuid(), eid),
            ZipPath(cid, Guid.NewGuid()),
            ZipPath(cid, crossEid),
            $"/api/v1/collections/xyz/entries/{eid:N}/download-all-url",
            $"/api/v1/collections/{cid:N}/entries/xyz/download-all-url"
        };
        foreach (var path in paths)
        {
            using var response = await SendAsync(Get(_proUserId, path));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal("NOT_FOUND", (await JsonOf(response)).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task NoCookie_Unauthenticated()
    {
        await StartAsync(gateOn: true);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid);

        using var response = await SendAsync(Get(null, ZipPath(cid, eid)));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task GateOff_FeatureDisabled()
    {
        await StartAsync(gateOn: false);
        var cid = await SeedCollectionAsync(_proUserId, "abcd2345");
        var eid = await SeedEntryAsync(cid);

        using var response = await SendAsync(Get(_proUserId, ZipPath(cid, eid)));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    // The minter emits the production host-style https URL; Azurite is path-style plain HTTP, so re-address the URL and
    // re-sign only the protocol line (same shim as DownloadAllUrlEndpointTests.StreamUrl). The minted values are unchanged.
    private static Uri StreamUrl(Uri minted)
    {
        var parts = minted.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => { var eq = p.IndexOf('='); return (k: p[..eq], v: p[(eq + 1)..]); })
            .ToList();

        var se = Uri.UnescapeDataString(parts.Single(p => p.k == "se").v);
        var rscd = Uri.UnescapeDataString(parts.Single(p => p.k == "rscd").v);
        var stringToSign = string.Join('\n',
        [
            "r", string.Empty, se, "/blob/" + AzuriteBuilder.AccountName + minted.AbsolutePath,
            string.Empty, string.Empty, "https,http", "2024", "b",
            string.Empty, string.Empty, string.Empty, rscd, string.Empty, string.Empty, string.Empty
        ]);

        using var hmac = new HMACSHA256(Convert.FromBase64String(AzuriteBuilder.AccountKey));
        var sig = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(stringToSign)));

        var newParts = parts.Select(p => p.k == "sig" ? "sig=" + Uri.EscapeDataString(sig) : p.k == "spr" ? "spr=https%2Chttp" : p.k + "=" + p.v);
        return new Uri(minted.GetLeftPart(UriPartial.Authority) + "/" + AzuriteBuilder.AccountName + minted.AbsolutePath + "?" + string.Join("&", newParts));
    }

    private sealed class TestFactory : WebApplicationFactory<Program>
    {
    }
}
