using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using wa.domain;

namespace wa.api.integration;

/// <summary>US-035-01 (AC-035-1, EC-035-1, EC-035-2, EC-035-4): POST /api/v1/albums/{id}/invite over a real host.</summary>
public class AlbumInviteEndpointTests : AlbumContributionHost
{
    private Task<HttpResponseMessage> InviteAsync(string body, Guid? userId, string? albumId = null) =>
        SendAsync(HttpMethod.Post, $"/api/v1/albums/{albumId ?? Album.Id.ToString("n")}/invite", userId, body);

    private static string Body(params string[] emails) => JsonSerializer.Serialize(new { emails });

    private List<EventEnvelope> InvitedEvents()
    {
        lock (Publisher.Published) return Publisher.Published.Where(e => e.Type == EventType.AlbumInvited).ToList();
    }

    private static string[] PayloadEmails(EventEnvelope e) =>
        JsonDocument.Parse(JsonSerializer.Serialize(e.Payload)).RootElement.GetProperty("emails").EnumerateArray().Select(x => x.GetString()!).ToArray();

    private async Task<int> ProMaxEmailsAsync()
    {
        var limitsJson = await Db.Set<Plan>().Where(p => p.Code == "pro").Select(p => p.LimitsJson).FirstAsync();
        return JsonDocument.Parse(limitsJson).RootElement.GetProperty("maxEmails").GetInt32();
    }

    [Fact]
    public async Task AC035_1_TwoAddresses_202_OneEvent()
    {
        await StartAsync();

        using var response = await InviteAsync(Body("ana@x.com, bo@x.com", "Ana@x.com"), OwnerId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal(2, json.GetProperty("invited").GetInt32());
        Assert.Equal(Album.Id.ToString("n"), json.GetProperty("id").GetString());
        var evt = Assert.Single(InvitedEvents());
        Assert.Equal(["ana@x.com", "bo@x.com"], PayloadEmails(evt));
        using var payload = JsonDocument.Parse(JsonSerializer.Serialize(evt.Payload));
        Assert.Equal(Album.Id, payload.RootElement.GetProperty("albumId").GetGuid());
    }

    [Fact]
    public async Task EC035_1_OwnerOwnAddress_Accepted()
    {
        await StartAsync();

        using var response = await InviteAsync(Body("album-owner@x.com"), OwnerId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(["album-owner@x.com"], PayloadEmails(Assert.Single(InvitedEvents())));
    }

    [Fact]
    public async Task EC035_4_OverMaxEmails_400_FieldEmails_NoEvent()
    {
        await StartAsync();
        var max = await ProMaxEmailsAsync();

        using var response = await InviteAsync(Body(Enumerable.Range(0, max + 1).Select(i => $"p{i}@x.com").ToArray()), OwnerId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var json = await JsonOf(response);
        Assert.Equal("VALIDATION", json.GetProperty("code").GetString());
        Assert.Equal("emails", json.GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Empty(InvitedEvents());
    }

    [Fact]
    public async Task InvalidAddress_400_NoEvent()
    {
        await StartAsync();

        using var response = await InviteAsync(Body("ana@x.com, nope"), OwnerId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("emails", (await JsonOf(response)).GetProperty("errors")[0].GetProperty("field").GetString());
        Assert.Empty(InvitedEvents());
    }

    [Fact]
    public async Task ClosedAlbum_StillAccepted()
    {
        await StartAsync();
        await SetAlbumAsync(AlbumStatus.Closed);

        using var response = await InviteAsync(Body("ana@x.com"), OwnerId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(InvitedEvents());
    }

    [Fact]
    public async Task NoSession_401_OtherUser_404_Malformed_404()
    {
        await StartAsync();

        using var anon = await InviteAsync(Body("ana@x.com"), null);
        using var other = await InviteAsync(Body("ana@x.com"), OtherUserId);
        using var malformed = await InviteAsync(Body("ana@x.com"), OwnerId, "not-a-guid");

        Assert.Equal(HttpStatusCode.Unauthorized, anon.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, other.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Empty(InvitedEvents());
    }

    [Fact]
    public async Task GateOff_FeatureDisabled()
    {
        await StartAsync(gateOn: false);

        using var response = await InviteAsync(Body("ana@x.com"), OwnerId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("FEATURE_DISABLED", (await JsonOf(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Detail_CarriesMaxEmails()
    {
        await StartAsync();
        var max = await ProMaxEmailsAsync();

        using var response = await SendAsync(HttpMethod.Get, $"/api/v1/albums/{Album.Id:n}", OwnerId);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(max, (await JsonOf(response)).GetProperty("limits").GetProperty("maxEmails").GetInt32());
    }
}
