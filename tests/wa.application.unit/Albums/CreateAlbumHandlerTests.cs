using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.application.unit.Telemetry;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.unit.Albums;

/// <summary>US-034-01: AC-034-1 (create + event + telemetry), AC-034-3 (Free blocked), FR-034-1 (password hashed, max size vs plan, title bounds), EC-034-4 (same title twice).</summary>
public class CreateAlbumHandlerTests
{
    private const long Quota = 5_000;
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("unit-test-key");
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();

    [Fact]
    public async Task Pro_Creates_SavesRow_PublishesEvent_EmitsTelemetry() // AC-034-1
    {
        var f = new Fixture(albums: true);

        var result = await Run(f, "Holiday 2026");

        var row = Assert.Single(f.Store.Added);
        Assert.Equal(Owner, row.OwnerAppUserId);
        Assert.Equal("Holiday 2026", row.Title);
        Assert.Equal(AlbumStatus.Active, row.Status);
        Assert.Equal(Now.UtcDateTime, row.CreatedAtUtc);
        Assert.Null(row.PasswordHash);
        Assert.Null(row.MaxSizeBytes);
        Assert.True(LinkId.IsWellFormed(row.LinkId));
        Assert.Equal(row.Id, result.AlbumId);
        Assert.Equal(row.LinkId, result.LinkId);
        Assert.False(result.HasPassword);
        Assert.DoesNotContain(typeof(CreateAlbumResult).GetProperties(), p => p.Name.Contains("Expir", StringComparison.OrdinalIgnoreCase));

        var envelope = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.AlbumCreated, envelope.Type);
        Assert.Equal(1, envelope.Version);
        Assert.Equal(row.Id.ToString("n"), envelope.PartitionKey);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(["albumId", "linkId", "ownerId"], doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        Assert.Equal("album_created", Assert.Single(f.Logger.Entries).RenderedText);
    }

    [Fact]
    public async Task Free_ThrowsForbidden_NothingStoredOrPublished() // AC-034-3
    {
        var f = new Fixture(albums: false);

        var ex = await Assert.ThrowsAsync<AlbumForbiddenException>(() => Run(f, "Holiday"));

        Assert.Equal("Albums require Pro.", ex.Message);
        Assert.Empty(f.Store.Added);
        Assert.Equal(0, f.Store.ExistsCalls);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task Free_WithEmptyTitle_StillForbidden() // AC-034-3, plan check before validation
    {
        await Assert.ThrowsAsync<AlbumForbiddenException>(() => Run(new Fixture(albums: false), ""));
    }

    [Fact]
    public async Task Password_StoredHashed_VerifiesWithAlbumIdKey() // FR-034-1
    {
        var f = new Fixture(albums: true);

        var result = await Run(f, "Holiday", "s3cret-pass");

        var row = Assert.Single(f.Store.Added);
        Assert.NotNull(row.PasswordHash);
        Assert.NotEqual("s3cret-pass", row.PasswordHash);
        Assert.True(result.HasPassword);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<string>().VerifyHashedPassword(row.Id.ToString("n"), row.PasswordHash!, "s3cret-pass"));
    }

    [Fact]
    public async Task EmptyPassword_StoresNoHash() // FR-034-1
    {
        var f = new Fixture(albums: true);

        var result = await Run(f, "Holiday", "");

        Assert.Null(Assert.Single(f.Store.Added).PasswordHash);
        Assert.False(result.HasPassword);
    }

    [Fact]
    public async Task MaxSize_Null_StoredNull_MeansPlanQuota() // FR-034-1 default
    {
        var f = new Fixture(albums: true);

        var result = await Run(f, "Holiday");

        Assert.Null(Assert.Single(f.Store.Added).MaxSizeBytes);
        Assert.Null(result.MaxSizeBytes);
    }

    [Theory]
    [InlineData(1L)]
    [InlineData(Quota)]
    public async Task MaxSize_WithinPlan_Accepted(long max) // FR-034-1
    {
        var f = new Fixture(albums: true);

        var result = await Run(f, "Holiday", maxSizeBytes: max);

        Assert.Equal(max, Assert.Single(f.Store.Added).MaxSizeBytes);
        Assert.Equal(max, result.MaxSizeBytes);
    }

    [Theory]
    [InlineData(Quota + 1)]
    [InlineData(0L)]
    [InlineData(-5L)]
    public async Task MaxSize_OutOfRange_IsValidationOnMaxSizeBytes(long max) // FR-034-1
    {
        var f = new Fixture(albums: true);

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Run(f, "Holiday", maxSizeBytes: max));

        Assert.Equal("maxSizeBytes", ex.Field);
        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\r\n ")]
    public async Task Title_Empty_IsValidationOnTitle(string? title) // FR-034-1
    {
        var f = new Fixture(albums: true);

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Run(f, title));

        Assert.Equal("title", ex.Field);
        Assert.Empty(f.Store.Added);
    }

    [Fact]
    public async Task Title_AtMax_Accepted_AboveMax_Rejected() // FR-034-1
    {
        var f = new Fixture(albums: true);
        await Run(f, "  " + new string('a', Album.TitleMaxLength) + "  ");
        Assert.Equal(Album.TitleMaxLength, Assert.Single(f.Store.Added).Title.Length);

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Run(new Fixture(albums: true), new string('a', Album.TitleMaxLength + 1)));
        Assert.Equal("title", ex.Field);
    }

    [Fact]
    public async Task SameTitleTwice_BothCreated_DistinctLinkIds() // EC-034-4
    {
        var f = new Fixture(albums: true);

        var first = await Run(f, "Client proofs");
        var second = await Run(f, "Client proofs");

        Assert.Equal(2, f.Store.Added.Count);
        Assert.NotEqual(first.LinkId, second.LinkId);
        Assert.NotEqual(first.AlbumId, second.AlbumId);
        Assert.All(f.Store.Added, a => Assert.Equal("Client proofs", a.Title));
    }

    [Fact]
    public async Task OneCollision_MintsASecondLinkId()
    {
        var f = new Fixture(albums: true, true, false);

        await Run(f, "T");

        Assert.Equal(2, f.Store.ExistsCalls);
        Assert.Single(f.Store.Added);
    }

    [Fact]
    public async Task TwoCollisions_Throw_NothingAddedOrPublished()
    {
        var f = new Fixture(albums: true, true, true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(f, "T"));

        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    private sealed class Fixture(bool albums, params bool[] existsAnswers)
    {
        public StubStore Store { get; } = new(existsAnswers);
        public RecordingPublisher Events { get; } = new();
        public RecordingLogger Logger { get; } = new();

        public CreateAlbumHandler Build() =>
            new(Store, new StubPlanContext(albums), Events, new WaTelemetryReporter(Logger, Key), new ManualTimeProvider(Now));
    }

    private static Task<CreateAlbumResult> Run(Fixture f, string? title, string? password = null, long? maxSizeBytes = null) =>
        f.Build().Handle(new CreateAlbumCommand(Owner, title, password, maxSizeBytes), CancellationToken.None);

    private sealed class StubStore(bool[] existsAnswers) : IAlbumStore
    {
        private int _next;
        public List<Album> Added { get; } = [];
        public int ExistsCalls { get; private set; }

        public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
        {
            ExistsCalls++;
            var answer = _next < existsAnswers.Length && existsAnswers[_next];
            _next++;
            return Task.FromResult(answer);
        }

        public Task AddAsync(Album album, CancellationToken ct)
        {
            Added.Add(album);
            return Task.CompletedTask;
        }

        public Task<List<Album>> ListByOwnerAsync(Guid ownerId, DateTime? afterUtc, Guid? afterIdExcluded, int take, CancellationToken ct) => throw new NotSupportedException();

        public Task<Album?> FindByLinkIdAsync(string linkId, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubPlanContext(bool albums) : IPlanContextAccessor
    {
        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext(albums ? "pro" : "free", new LimitsRecord { StorageQuota = Quota }, new PlanFeatures { Albums = albums }));
    }

    private sealed class RecordingPublisher : IEventPublisher
    {
        public List<EventEnvelope> Published { get; } = [];

        public Task<DomainEventRecord> PublishAsync(EventEnvelope envelope, CancellationToken cancellationToken)
        {
            Published.Add(envelope);
            return Task.FromResult(new DomainEventRecord { EventId = envelope.EventId, IsPublished = true });
        }
    }
}
