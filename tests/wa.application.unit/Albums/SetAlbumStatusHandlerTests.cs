using System.Text.Json;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-04 (AC-036-4): the owner closes and re-opens an album.</summary>
public class SetAlbumStatusHandlerTests
{
    private readonly AlbumWorld _w = new();

    private Task<SetAlbumStatusResult> Set(string? status, Guid? owner = null, Guid? albumId = null) =>
        new SetAlbumStatusHandler(_w.Store, _w.Events, _w.Time)
            .Handle(new SetAlbumStatusCommand(owner ?? _w.Album.OwnerAppUserId, albumId ?? _w.Album.Id, status), CancellationToken.None);

    private static void AssertPayload(EventEnvelope env, Guid albumId, string from, string to)
    {
        Assert.Equal(EventType.AlbumStatusChanged, env.Type);
        Assert.Equal(albumId.ToString("n"), env.PartitionKey);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(env.Payload));
        Assert.Equal(albumId, doc.RootElement.GetProperty("albumId").GetGuid());
        Assert.Equal(from, doc.RootElement.GetProperty("from").GetString());
        Assert.Equal(to, doc.RootElement.GetProperty("to").GetString());
    }

    [Fact]
    public async Task Close_ActiveAlbum_WritesClosed_PublishesActiveToClosed()
    {
        var r = await Set("closed");

        Assert.Equal(AlbumStatus.Closed, r.Status);
        Assert.Equal(AlbumStatus.Closed, _w.Album.Status);
        Assert.Single(_w.Store.StatusWrites);
        AssertPayload(Assert.Single(_w.Events.Published), _w.Album.Id, "active", "closed");
    }

    [Fact]
    public async Task Reopen_ClosedAlbum_WritesActive_PublishesClosedToActive()
    {
        _w.Album.Status = AlbumStatus.Closed;

        var r = await Set("active");

        Assert.Equal(AlbumStatus.Active, r.Status);
        Assert.Equal(AlbumStatus.Active, _w.Album.Status);
        AssertPayload(Assert.Single(_w.Events.Published), _w.Album.Id, "closed", "active");
    }

    [Fact]
    public async Task CloseAndReopenTwice_EveryChangePublishes()
    {
        await Set("closed");
        await Set("active");
        await Set("closed");
        await Set("active");

        Assert.Equal(4, _w.Events.Published.Count);
        Assert.Equal(4, _w.Store.StatusWrites.Count);
    }

    [Theory]
    [InlineData("active")]
    [InlineData("closed")]
    public async Task SameStatus_NoWrite_NoEvent(string status)
    {
        _w.Album.Status = AlbumStatus.FromWireName(status)!.Value;

        var r = await Set(status);

        Assert.Equal(AlbumStatus.FromWireName(status), r.Status);
        Assert.Empty(_w.Store.StatusWrites);
        Assert.Empty(_w.Events.Published);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("open")]
    [InlineData("Closed")]
    [InlineData("deleted")]
    public async Task BadStatus_FieldStatus_NothingWritten(string? status)
    {
        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Set(status));

        Assert.Equal("status", ex.Field);
        Assert.Empty(_w.Store.StatusWrites);
        Assert.Empty(_w.Events.Published);
    }

    [Fact]
    public async Task NotOwner_NotFound_NothingWritten()
    {
        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Set("closed", Guid.NewGuid()));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
        Assert.Equal(AlbumStatus.Active, _w.Album.Status);
        Assert.Empty(_w.Store.StatusWrites);
        Assert.Empty(_w.Events.Published);
    }

    [Fact]
    public async Task UnknownAlbum_NotFound()
    {
        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Set("closed", albumId: Guid.NewGuid()));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
    }

    [Fact]
    public async Task CloseWithZeroItems_Allowed()
    {
        Assert.Empty(_w.Store.Totals);

        var r = await Set("closed");

        Assert.Equal(AlbumStatus.Closed, r.Status);
    }

    [Fact]
    public async Task Close_DoesNotRevokeLinks()
    {
        await Set("closed");

        Assert.Null(_w.Row.RevokedAtUtc);
        Assert.Empty(_w.Store.Issued);
    }
}
