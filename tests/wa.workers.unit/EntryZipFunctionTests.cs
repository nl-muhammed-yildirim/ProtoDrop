using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Blob;
using wa.application.Limits;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.UseCases.Transfers;
using wa.domain;
using Xunit;

namespace wa.workers.unit;

/// <summary>US-027-02 (AC-027-2, EC-027-1): the f-zip entry trigger — route contract, auth, 404/413 rules, cache hit, exact generation, failure cleanup.</summary>
public class EntryZipFunctionTests
{
    private const string Sign = "test-sign-key";
    private static readonly Guid Cid = Guid.NewGuid();
    private static readonly Guid Eid = Guid.NewGuid();

    private static HttpTriggerAttribute Trigger()
    {
        var run = typeof(EntryZipFunction).GetMethod(nameof(EntryZipFunction.Run))!;
        return run.GetParameters()
            .Select(p => p.GetCustomAttribute<HttpTriggerAttribute>())
            .Single(a => a is not null)!;
    }

    [Fact]
    public void Run_TriggerRoute_EqualsSharedContract() => Assert.Equal(ZipHandOff.EntryRoute, Trigger().Route);

    [Fact]
    public void Run_EveryRoutePlaceholder_HasMatchingParameterName()
    {
        var run = typeof(EntryZipFunction).GetMethod(nameof(EntryZipFunction.Run))!;
        var parameterNames = run.GetParameters().Select(p => p.Name).ToList();
        var placeholders = Regex.Matches(Trigger().Route!, @"\{(\w+)(:[^}]*)?\}").Select(m => m.Groups[1].Value).ToList();

        Assert.Equal(2, placeholders.Count);
        foreach (var name in placeholders)
            Assert.Contains(name, parameterNames, StringComparer.Ordinal);
    }

    [Fact]
    public void Run_TriggerIsPostOnly()
    {
        var methods = Trigger().Methods;

        Assert.NotNull(methods);
        Assert.Single(methods!);
        Assert.Equal("post", methods![0], ignoreCase: true);
    }

    [Fact]
    public async Task MissingSign_401()
    {
        var (fn, _, _) = Build(Source());

        var r = await fn.Run(null!, new TestHttpRequest(), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
    }

    [Fact]
    public async Task MalformedIds_404()
    {
        var (fn, _, _) = Build(Source());

        var r1 = await fn.Run(null!, new TestHttpRequest(Sign), "nope", Eid.ToString("n"));
        var r2 = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), "nope");

        Assert.Equal(HttpStatusCode.NotFound, r1.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, r2.StatusCode);
    }

    [Fact]
    public async Task UnknownEntry_404()
    {
        var (fn, _, _) = Build(null);

        var r = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task ZeroFiles_404()
    {
        var (fn, _, _) = Build(new EntryZipSource(Guid.NewGuid(), "pro", []));

        var r = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.NotFound, r.StatusCode);
    }

    [Fact]
    public async Task OverOwnerCap_413_LimitsResolvedForOwnerPlan()
    {
        var (fn, store, limits) = Build(new EntryZipSource(Guid.NewGuid(), "pro", [new PublicFileItem(Guid.NewGuid(), "a", 600), new PublicFileItem(Guid.NewGuid(), "b", 401)]), cap: 1000);

        var r = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
        Assert.Equal("pro", limits.Asked.Single());
        Assert.Empty(store.Uploads);
    }

    [Fact]
    public async Task ExistingZip_200_NoUpload()
    {
        var (fn, store, _) = Build(Source());
        store.Blobs[BlobPaths.CollectionEntryZip(Cid, Eid)] = [1];

        var r = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Empty(store.Uploads);
        Assert.Empty(store.Downloads);
    }

    [Fact]
    public async Task ThreeFiles_UploadsZipOfExactlyThoseFiles()
    {
        var f1 = new PublicFileItem(Guid.NewGuid(), "cv.pdf", 3);
        var f2 = new PublicFileItem(Guid.NewGuid(), "cv.pdf", 2);
        var f3 = new PublicFileItem(Guid.NewGuid(), "photo.png", 1);
        var (fn, store, _) = Build(new EntryZipSource(Guid.NewGuid(), "pro", [f1, f2, f3]));
        store.Blobs[BlobPaths.CollectionEntryFile(Cid, Eid, f1.FileId)] = [1, 1, 1];
        store.Blobs[BlobPaths.CollectionEntryFile(Cid, Eid, f2.FileId)] = [2, 2];
        store.Blobs[BlobPaths.CollectionEntryFile(Cid, Eid, f3.FileId)] = [3];

        var r = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal([BlobPaths.CollectionEntryZip(Cid, Eid)], store.Uploads);
        Assert.Equal(
            [BlobPaths.CollectionEntryFile(Cid, Eid, f1.FileId), BlobPaths.CollectionEntryFile(Cid, Eid, f2.FileId), BlobPaths.CollectionEntryFile(Cid, Eid, f3.FileId)],
            store.Downloads);
        using var zip = new ZipArchive(new MemoryStream(store.Blobs[BlobPaths.CollectionEntryZip(Cid, Eid)]), ZipArchiveMode.Read);
        Assert.Equal(["cv.pdf", "cv_1.pdf", "photo.png"], zip.Entries.Select(e => e.FullName).ToArray());
    }

    [Fact]
    public async Task GenerationFailure_500_DeletesPartial()
    {
        var f1 = new PublicFileItem(Guid.NewGuid(), "a.txt", 1);
        var (fn, store, _) = Build(new EntryZipSource(Guid.NewGuid(), "pro", [f1]));
        store.FailDownloadOf = BlobPaths.CollectionEntryFile(Cid, Eid, f1.FileId);
        store.Blobs[store.FailDownloadOf] = [1];

        var r = await fn.Run(null!, new TestHttpRequest(Sign), Cid.ToString("n"), Eid.ToString("n"));

        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal([BlobPaths.CollectionEntryZip(Cid, Eid)], store.Deletes);
        Assert.Empty(store.Uploads);
    }

    private static EntryZipSource Source() => new(Guid.NewGuid(), "pro", [new PublicFileItem(Guid.NewGuid(), "a.txt", 1)]);

    private static (EntryZipFunction Fn, InMemoryBlobStore Store, StubLimits Limits) Build(EntryZipSource? source, long cap = 1_000_000)
    {
        var store = new InMemoryBlobStore();
        var limits = new StubLimits(cap);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Wa:Zip:SignKey"] = Sign }).Build();
        var telemetry = new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, [0]);
        var fn = new EntryZipFunction(store, new StubSource(source), limits, telemetry, config, NullLogger<EntryZipFunction>.Instance);
        return (fn, store, limits);
    }

    private sealed class StubSource(EntryZipSource? source) : ICollectionEntryZipSource
    {
        public Task<EntryZipSource?> GetAsync(Guid collectionId, Guid entryId, CancellationToken ct) => Task.FromResult(source);
    }

    private sealed class StubLimits(long cap) : ILimitsProvider
    {
        public List<string?> Asked { get; } = [];

        public Task<LimitsRecord> Resolve(string? planCode, CancellationToken cancellationToken = default)
        {
            Asked.Add(planCode);
            return Task.FromResult(new LimitsRecord { MaxZipSize = cap });
        }
    }
}
