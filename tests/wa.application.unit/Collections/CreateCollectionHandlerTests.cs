using System.Text.Json;
using wa.application.Limits;
using wa.application.Ports;
using wa.application.Telemetry;
using wa.application.UseCases.Collections;
using wa.application.unit.Telemetry;
using wa.domain;
using wa.domain.ValueObjects;

namespace wa.application.unit.Collections;

/// <summary>US-025-01: AC-025-1 (create + event + telemetry), AC-025-4 (Free gate), EC-025-1 (collision), EC-025-3 (text) and the caps.</summary>
public class CreateCollectionHandlerTests
{
    private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("unit-test-key");
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Owner = Guid.NewGuid();

    [Fact]
    public async Task NoToggles_AppliesDefaults_NameEmailFiles_TrueFalseTrue() // US-025-03 edge case
    {
        var f = new Fixture(collect: true, false);

        var result = await Run(f, "T");

        var row = Assert.Single(f.Store.Added);
        Assert.True(row.RequireName);
        Assert.False(row.RequireEmail);
        Assert.True(row.RequireFiles);
        Assert.True(result.RequireName);
        Assert.False(result.RequireEmail);
        Assert.True(result.RequireFiles);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    public async Task ExplicitToggles_StoredVerbatim(bool n, bool e, bool fl)
    {
        var f = new Fixture(collect: true, false);

        var result = await Run(f, "T", null, n, e, fl);

        var row = Assert.Single(f.Store.Added);
        Assert.Equal((n, e, fl), (row.RequireName, row.RequireEmail, row.RequireFiles));
        Assert.Equal((n, e, fl), (result.RequireName, result.RequireEmail, result.RequireFiles));
    }

    [Fact]
    public async Task FutureDue_StoredOpen_ResultCarriesDue() // AC-025-1 with a due date
    {
        var f = new Fixture(collect: true);
        var due = Now.UtcDateTime.AddDays(7);

        var result = await Run(f, "T", dueAt: due.ToString("O"));

        var row = Assert.Single(f.Store.Added);
        Assert.Equal(due, row.DueAtUtc);
        Assert.Equal(CollectionStatus.Open, row.Status);
        Assert.Equal(due, result.DueAtUtc);
        Assert.Equal(CollectionStatus.Open, result.Status);
    }

    [Fact]
    public async Task PastDue_StoredPastDue() // EC-025-4
    {
        var f = new Fixture(collect: true);
        var due = Now.UtcDateTime.AddDays(-1);

        var result = await Run(f, "T", dueAt: due.ToString("O"));

        var row = Assert.Single(f.Store.Added);
        Assert.Equal(due, row.DueAtUtc);
        Assert.Equal(CollectionStatus.PastDue, row.Status);
        Assert.Equal(CollectionStatus.PastDue, result.Status);
    }

    [Fact]
    public async Task OffsetInput_StoredAsUtc() // D-24 wire
    {
        var f = new Fixture(collect: true);

        await Run(f, "T", dueAt: "2026-12-05T23:59:59.999+01:00");

        Assert.Equal(new DateTime(2026, 12, 5, 22, 59, 59, 999, DateTimeKind.Utc), Assert.Single(f.Store.Added).DueAtUtc);
    }

    [Fact]
    public async Task NoDue_NullAndOpen()
    {
        var f = new Fixture(collect: true);

        var result = await Run(f, "T");

        var row = Assert.Single(f.Store.Added);
        Assert.Null(row.DueAtUtc);
        Assert.Equal(CollectionStatus.Open, row.Status);
        Assert.Null(result.DueAtUtc);
    }

    [Theory]
    [InlineData("tomorrow")]
    [InlineData("")]
    public async Task MalformedDue_ThrowsValidation_FieldDueAt_NoStore(string dueAt)
    {
        var f = new Fixture(collect: true);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => Run(f, "T", dueAt: dueAt));

        Assert.Equal("dueAt", ex.Field);
        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    [Theory]
    [InlineData("9999-12-31T22:59:59.999Z")]
    [InlineData("9999-12-31T23:59:59-05:00")] // UTC instant past DateTime.MaxValue: must be a validation error, not an exception
    [InlineData("9999-12-31T23:59:59.9999999Z")]
    public async Task DueWhoseGraceOverflows_ThrowsValidation_FieldDueAt_NoStore(string dueAt)
    {
        var f = new Fixture(collect: true);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => Run(f, "T", dueAt: dueAt));

        Assert.Equal("dueAt", ex.Field);
        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    [Fact]
    public async Task LastRepresentableDue_Accepted()
    {
        var f = new Fixture(collect: true);
        var due = wa.domain.Collections.CollectionLifecycle.LatestDueAtUtc;

        await Run(f, "T", dueAt: due.ToString("O"));

        Assert.Equal(due, Assert.Single(f.Store.Added).DueAtUtc);
    }

    [Fact]
    public async Task Free_WithMalformedDue_StillForbidden() // order pin: plan check before validation
    {
        var f = new Fixture(collect: false);

        await Assert.ThrowsAsync<CollectionForbiddenException>(() => Run(f, "T", dueAt: "tomorrow"));
    }

    private sealed class Fixture(bool collect, params bool[] existsAnswers)
    {
        public StubStore Store { get; } = new(existsAnswers);
        public RecordingPublisher Events { get; } = new();
        public RecordingLogger Logger { get; } = new();

        public CreateCollectionHandler Build() =>
            new(Store, new StubPlanContext(collect), Events, new WaTelemetryReporter(Logger, Key), new ManualTimeProvider(Now));
    }

    private static Task<CreateCollectionResult> Run(Fixture f, string? title, string? description = null, bool? requireName = null, bool? requireEmail = null, bool? requireFiles = null, string? dueAt = null) =>
        f.Build().Handle(new CreateCollectionCommand(Owner, title, description, requireName, requireEmail, requireFiles, dueAt), CancellationToken.None);

    [Fact]
    public async Task Free_ThrowsForbidden_NoStoreNoEventNoTelemetry() // AC-025-4
    {
        var f = new Fixture(collect: false);

        await Assert.ThrowsAsync<CollectionForbiddenException>(() => Run(f, "Client onboarding"));

        Assert.Empty(f.Store.Added);
        Assert.Equal(0, f.Store.ExistsCalls);
        Assert.Empty(f.Events.Published);
        Assert.Empty(f.Logger.Entries);
    }

    [Fact]
    public async Task Free_WithEmptyTitle_StillForbidden_NotValidation() // order pin: plan check before validation
    {
        var f = new Fixture(collect: false);

        await Assert.ThrowsAsync<CollectionForbiddenException>(() => Run(f, ""));
    }

    [Fact]
    public async Task Pro_Creates_SavesRow_PublishesEvent_EmitsTelemetry() // AC-025-1
    {
        var f = new Fixture(collect: true);

        var result = await Run(f, "Client onboarding", "Send your ID and contract.");

        var row = Assert.Single(f.Store.Added);
        Assert.Equal(Owner, row.OwnerAppUserId);
        Assert.Equal("Client onboarding", row.Title);
        Assert.Equal("Send your ID and contract.", row.Description);
        Assert.Equal(CollectionStatus.Open, row.Status);
        Assert.Null(row.DueAtUtc);
        Assert.Equal(Now.UtcDateTime, row.CreatedAtUtc);
        Assert.Equal(LinkId.Length, row.LinkId.Length);
        Assert.All(row.LinkId, c => Assert.Contains(c, LinkId.Charset));
        Assert.Equal(row.Id, result.CollectionId);
        Assert.Equal(row.LinkId, result.LinkId);

        var envelope = Assert.Single(f.Events.Published);
        Assert.Equal(EventType.CollectionCreated, envelope.Type);
        Assert.Equal(row.Id.ToString("n"), envelope.PartitionKey);
        Assert.Equal(Now.UtcDateTime, envelope.OccurredAtUtc);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope.Payload));
        Assert.Equal(["collectionId", "linkId", "ownerId"], doc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());

        Assert.Equal("collection_created", Assert.Single(f.Logger.Entries).RenderedText);
    }

    [Fact]
    public async Task Title_WithCrLfAndEmoji_StoredNormalized() // EC-025-3
    {
        var f = new Fixture(collect: true);

        await Run(f, "  Client\r\nonboarding \U0001F680 ");

        Assert.Equal("Client onboarding \U0001F680", Assert.Single(f.Store.Added).Title);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\r\n ")]
    public async Task Title_EmptyAfterNormalization_IsValidationOnTitle(string? title)
    {
        var f = new Fixture(collect: true);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => Run(f, title));

        Assert.Equal("title", ex.Field);
        Assert.Empty(f.Store.Added);
    }

    [Fact]
    public async Task Title_AtMax_Accepted_AboveMax_Rejected()
    {
        var f = new Fixture(collect: true);
        await Run(f, new string('a', Collection.TitleMaxLength));
        Assert.Single(f.Store.Added);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => Run(new Fixture(collect: true), new string('a', Collection.TitleMaxLength + 1)));
        Assert.Equal("title", ex.Field);
    }

    [Fact]
    public async Task Description_AtMax_Accepted_AboveMax_Rejected()
    {
        var f = new Fixture(collect: true);
        await Run(f, "T", new string('d', Collection.DescriptionMaxLength));
        Assert.Single(f.Store.Added);

        var ex = await Assert.ThrowsAsync<CollectionValidationException>(() => Run(new Fixture(collect: true), "T", new string('d', Collection.DescriptionMaxLength + 1)));
        Assert.Equal("description", ex.Field);
    }

    [Fact]
    public async Task Description_Whitespace_StoredAsNull()
    {
        var f = new Fixture(collect: true);

        await Run(f, "T", "  \r\n ");

        Assert.Null(Assert.Single(f.Store.Added).Description);
    }

    [Fact]
    public async Task OneCollision_MintsASecondLinkId()
    {
        var f = new Fixture(collect: true, true, false);

        await Run(f, "T");

        Assert.Equal(2, f.Store.ExistsCalls);
        Assert.Single(f.Store.Added);
    }

    [Fact]
    public async Task TwoCollisions_Throw_NothingAddedOrPublished() // EC-025-1
    {
        var f = new Fixture(collect: true, true, true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(f, "T"));

        Assert.Empty(f.Store.Added);
        Assert.Empty(f.Events.Published);
    }

    private sealed class StubStore(bool[] existsAnswers) : ICollectionStore
    {
        private int _next;
        public List<Collection> Added { get; } = [];
        public int ExistsCalls { get; private set; }

        public Task<bool> LinkIdExistsAsync(string linkId, CancellationToken ct)
        {
            ExistsCalls++;
            var answer = _next < existsAnswers.Length && existsAnswers[_next];
            _next++;
            return Task.FromResult(answer);
        }

        public Task AddAsync(Collection collection, CancellationToken ct)
        {
            Added.Add(collection);
            return Task.CompletedTask;
        }

        public Task<Collection?> FindByLinkIdAsync(string linkId, CancellationToken ct) => Task.FromResult<Collection?>(null);

        public Task<CollectionReopening?> ReopenAsync(Guid ownerId, Guid collectionId, DateTime? newDueAtUtc, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class StubPlanContext(bool collect) : IPlanContextAccessor
    {
        public Task<PlanContext> GetAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlanContext(collect ? "pro" : "free", new LimitsRecord(), new PlanFeatures { Collect = collect }));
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
