using System.Text.Json;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-04 (AC-036-4): the owner closes and re-opens an album.</summary>
public class SetAlbumStatusHandlerTests
{
    private readonly AlbumWorld _w = new();

    private Task<SetAlbumStatusResult> Set(string? status, Guid? owner = null, Guid? albumId = null, string? cover = null) =>
        new SetAlbumStatusHandler(_w.Store, _w.Events, _w.Time)
            .Handle(new SetAlbumStatusCommand(owner ?? _w.Album.OwnerAppUserId, albumId ?? _w.Album.Id, status, cover), CancellationToken.None);

    private AlbumItem AddItem(Guid? albumId = null)
    {
        var item = new AlbumItem { Id = Guid.NewGuid(), AlbumId = albumId ?? _w.Album.Id, BlobRefId = Guid.NewGuid(), OriginalName = "a.jpg", SortOrder = _w.Store.Items.Count };
        _w.Store.Items.Add(item);
        return item;
    }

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

    [Fact]
    public async Task Cover_ItemOfAlbum_WritesBlobRef_NoEvent_AnswersCurrentStatus() // AC2
    {
        AddItem();
        var item = AddItem();

        var r = await Set(null, cover: item.Id.ToString("n"));

        Assert.Equal(item.BlobRefId, _w.Album.CoverBlobRefId);
        Assert.Empty(_w.Events.Published);
        Assert.Empty(_w.Store.StatusWrites);
        Assert.Equal(AlbumStatus.Active, r.Status);
    }

    [Fact]
    public async Task Cover_ItemOfOtherAlbum_ValidationCoverItemId_NothingChanges() // AC3
    {
        var foreign = AddItem(Guid.NewGuid());

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Set("closed", cover: foreign.Id.ToString("n")));

        Assert.Equal("coverItemId", ex.Field);
        Assert.Empty(_w.Store.StatusWrites);
        Assert.Empty(_w.Store.CoverWrites);
        Assert.Equal(AlbumStatus.Active, _w.Album.Status);
        Assert.Empty(_w.Events.Published);
    }

    [Theory]
    [InlineData("x")]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task Cover_Malformed_Validation(string cover)
    {
        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Set(null, cover: cover));

        Assert.Equal("coverItemId", ex.Field);
        Assert.Empty(_w.Store.CoverWrites);
    }

    [Fact]
    public async Task Cover_NotOwner_NotFound() // AC4
    {
        var item = AddItem();

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Set(null, Guid.NewGuid(), cover: item.Id.ToString("n")));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
        Assert.Empty(_w.Store.CoverWrites);
        Assert.Null(_w.Album.CoverBlobRefId);
    }

    [Fact]
    public async Task StatusOnly_LeavesCover() // AC5
    {
        var item = AddItem();
        _w.Album.CoverBlobRefId = item.BlobRefId;

        await Set("closed");

        Assert.Equal(item.BlobRefId, _w.Album.CoverBlobRefId);
        Assert.Empty(_w.Store.CoverWrites);
    }

    [Fact]
    public async Task EmptyBody_StillStatusValidation()
    {
        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Set(null));

        Assert.Equal("status", ex.Field);
    }
}
