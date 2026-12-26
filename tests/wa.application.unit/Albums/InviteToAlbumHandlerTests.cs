using System.Text.Json;
using Microsoft.Extensions.Logging;
using wa.application.Telemetry;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-035-01 (AC-035-1, EC-035-1, EC-035-4): the owner's album invite.</summary>
public class InviteToAlbumHandlerTests
{
    private readonly AlbumWorld _w = new();
    private readonly Recorder _logger = new();

    public InviteToAlbumHandlerTests() => _w.Limits.Limits.MaxEmails = 3;

    private Task<InviteToAlbumResult> Invite(string?[] emails, Guid? owner = null) =>
        new InviteToAlbumHandler(_w.Store, _w.Limits, _w.Events, new WaTelemetryReporter(_logger, new byte[32]), _w.Time)
            .Handle(new InviteToAlbumCommand(owner ?? _w.Album.OwnerAppUserId, _w.Album.Id, emails), CancellationToken.None);

    private static string[] PayloadEmails(EventEnvelope e) =>
        JsonDocument.Parse(JsonSerializer.Serialize(e.Payload)).RootElement.GetProperty("emails").EnumerateArray().Select(x => x.GetString()!).ToArray();

    [Fact]
    public async Task TwoAddresses_OneEventWithBoth_AlbumShared()
    {
        var r = await Invite(["a@x.com, B@x.com"]);

        var e = Assert.Single(_w.Events.Published);
        Assert.Equal(EventType.AlbumInvited, e.Type);
        Assert.Equal(["a@x.com", "b@x.com"], PayloadEmails(e));
        Assert.Equal(_w.Album.Id.ToString("n"), e.PartitionKey);
        Assert.Equal(2, r.Invited);
        Assert.Contains("album_shared", _logger.Entries);
    }

    [Fact]
    public async Task Duplicates_NormalizedAndDeduped()
    {
        var r = await Invite(["A@x.com; a@x.com", " a@x.com "]);

        Assert.Equal(["a@x.com"], PayloadEmails(Assert.Single(_w.Events.Published)));
        Assert.Equal(1, r.Invited);
    }

    [Fact]
    public async Task OwnerOwnAddress_Kept()
    {
        await Invite(["album-owner@x.com"]);

        Assert.Equal(["album-owner@x.com"], PayloadEmails(Assert.Single(_w.Events.Published)));
    }

    [Fact]
    public async Task AtLimit_Passes_OverLimit_400()
    {
        await Invite(["a@x.com,b@x.com,c@x.com"]);
        Assert.Single(_w.Events.Published);

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Invite(["a@x.com,b@x.com,c@x.com,d@x.com"]));

        Assert.Equal("emails", ex.Field);
        Assert.Single(_w.Events.Published);
    }

    [Fact]
    public async Task OverLimit_MessageIsPinned_WebParsesTheMax()
    {
        var max = _w.Limits.Limits.MaxEmails;

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Invite(["a@x.com,b@x.com,c@x.com,d@x.com"]));

        Assert.Equal("emails", ex.Field);
        Assert.Equal($"You can invite at most {max} people at once.", ex.Message);
    }

    [Theory]
    [InlineData]
    [InlineData("  ")]
    [InlineData("a@x.com, nope")]
    [InlineData("Maria <m@x.com>")]
    public async Task Invalid_FieldEmails(params string[] emails)
    {
        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Invite(emails));

        Assert.Equal("emails", ex.Field);
        Assert.Empty(_w.Events.Published);
    }

    [Fact]
    public async Task NotOwner_NotFound()
    {
        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Invite(["a@x.com"], Guid.NewGuid()));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
        Assert.Empty(_w.Events.Published);
    }

    [Fact]
    public async Task ClosedAlbum_StillInvites()
    {
        _w.Album.Status = AlbumStatus.Closed;

        await Invite(["a@x.com"]);

        Assert.Single(_w.Events.Published);
    }

    private sealed class Recorder : ILogger<WaTelemetryReporter>
    {
        public List<string> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add(formatter(state, exception));
    }
}
