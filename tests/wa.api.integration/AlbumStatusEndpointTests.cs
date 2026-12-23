using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.api.integration;

/// <summary>US-036-04 (FR-036-6, AC-036-4, EC-035-2): the owner closes and re-opens an album over a real host.</summary>
public class AlbumStatusEndpointTests : AlbumContributionHost
{
    private Task<HttpResponseMessage> PatchAsync(string status, Guid? userId, Guid? albumId = null) =>
        SendAsync(HttpMethod.Patch, $"/api/v1/albums/{albumId ?? Album.Id:n}", userId, $"{{\"status\":\"{status}\"}}");

    private Task<HttpResponseMessage> StateAsync(string token) =>
        SendAsync(HttpMethod.Get, $"/api/v1/public/albums/{Album.LinkId}/contribute?t={token}");

    private async Task<byte> StoredStatusAsync() =>
        await Db.Set<Album>().AsNoTracking().Where(a => a.Id == Album.Id).Select(a => a.Status).FirstAsync();

    private List<EventEnvelope> StatusEvents()
    {
        lock (Publisher.Published) return Publisher.Published.Where(e => e.Type == EventType.AlbumStatusChanged).ToList();
    }

    [Fact]
    public async Task AC036_4_Close_OldLinkSeesClosed_UploadRefused_OwnerStillUploads()
    {
        await StartAsync();
        var token = await InviteAsync();
        Assert.Empty(await ItemsAsync());

        using var close = await PatchAsync("closed", OwnerId);

        Assert.Equal(HttpStatusCode.OK, close.StatusCode);
        var body = await JsonOf(close);
        Assert.Equal("closed", body.GetProperty("status").GetString());
        Assert.Equal(Album.Id.ToString("n"), body.GetProperty("id").GetString());
        Assert.Equal(AlbumStatus.Closed, await StoredStatusAsync());

        using var state = await StateAsync(token);
        Assert.Equal(HttpStatusCode.OK, state.StatusCode);
        Assert.Equal("closed", (await JsonOf(state)).GetProperty("status").GetString());

        using var draft = await DraftAsync(token, null, ("a.png", 1));
        Assert.Equal(HttpStatusCode.Forbidden, draft.StatusCode);
        Assert.Contains("This album is closed.", await draft.Content.ReadAsStringAsync());

        using var owner = await UploadAsync(null, OwnerId, null, ("a.png", new byte[] { 1 }));
        Assert.Equal(HttpStatusCode.Created, owner.StatusCode);

        using var list = await SendAsync(HttpMethod.Get, "/api/v1/albums", OwnerId);
        Assert.Equal("closed", (await JsonOf(list)).GetProperty("items")[0].GetProperty("status").GetString());

        var evt = Assert.Single(StatusEvents());
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(evt.Payload));
        Assert.Equal("active", payload.RootElement.GetProperty("from").GetString());
        Assert.Equal("closed", payload.RootElement.GetProperty("to").GetString());
    }

    [Fact]
    public async Task AC036_4_Reopen_SameLinkUploadsAgain()
    {
        await StartAsync();
        var token = await InviteAsync();
        using var close = await PatchAsync("closed", OwnerId);
        Assert.Equal(HttpStatusCode.OK, close.StatusCode);

        using var reopen = await PatchAsync("active", OwnerId);

        Assert.Equal(HttpStatusCode.OK, reopen.StatusCode);
        Assert.Equal("active", (await JsonOf(reopen)).GetProperty("status").GetString());
        using var state = await StateAsync(token);
        Assert.Equal("active", (await JsonOf(state)).GetProperty("status").GetString());
        using var upload = await UploadAsync(token, null, "Maria", ("b.png", new byte[] { 2 }));
        Assert.Equal(HttpStatusCode.Created, upload.StatusCode);
        Assert.Equal(2, StatusEvents().Count);
    }

    [Fact]
    public async Task SameStatus_200_NoEvent()
    {
        await StartAsync();

        using var response = await PatchAsync("active", OwnerId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("active", (await JsonOf(response)).GetProperty("status").GetString());
        Assert.Empty(StatusEvents());
    }

    [Fact]
    public async Task BadStatus_400_FieldStatus()
    {
        await StartAsync();

        using var open = await PatchAsync("open", OwnerId);
        using var empty = await SendAsync(HttpMethod.Patch, $"/api/v1/albums/{Album.Id:n}", OwnerId, "{}");

        foreach (var response in new[] { open, empty })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var json = await JsonOf(response);
            Assert.Equal("VALIDATION", json.GetProperty("code").GetString());
            Assert.Equal("status", json.GetProperty("errors")[0].GetProperty("field").GetString());
        }

        Assert.Equal(AlbumStatus.Active, await StoredStatusAsync());
    }

    [Fact]
    public async Task NoSession_401_OtherUser_404_Malformed_404()
    {
        await StartAsync();

        using var anonymous = await PatchAsync("closed", null);
        using var other = await PatchAsync("closed", OtherUserId);
        using var malformed = await SendAsync(HttpMethod.Patch, "/api/v1/albums/not-a-guid", OwnerId, "{\"status\":\"closed\"}");

        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("UNAUTHENTICATED", (await JsonOf(anonymous)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(other)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Equal("NOT_FOUND", (await JsonOf(malformed)).GetProperty("code").GetString());
        Assert.Equal(AlbumStatus.Active, await StoredStatusAsync());
    }

    [Fact]
    public async Task GateOff_Patch_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var response = await PatchAsync("closed", OwnerId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }
}
