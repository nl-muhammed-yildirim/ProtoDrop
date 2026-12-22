using System.Text.Json;
using wa.application.UseCases.Albums;
using wa.domain;

namespace wa.application.unit.Albums;

/// <summary>US-036-01 (AC-036-5): inviting a contributor.</summary>
public class InviteAlbumContributorHandlerTests
{
    private readonly AlbumWorld _w = new();

    private Task<InviteAlbumContributorResult> Invite(string? email, Guid? owner = null) =>
        new InviteAlbumContributorHandler(_w.Store, _w.Events, _w.Time)
            .Handle(new InviteAlbumContributorCommand(owner ?? _w.Album.OwnerAppUserId, _w.Album.Id, email), CancellationToken.None);

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("no-at-sign")]
    [InlineData("Maria <maria@example.com>")]
    public async Task BadEmail_FieldEmail(string? email)
    {
        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Invite(email));

        Assert.Equal("email", ex.Field);
        Assert.Empty(_w.Store.Issued);
    }

    [Fact]
    public async Task TooLongEmail_FieldEmail()
    {
        var email = new string('a', 309) + "@example.com"; // 321 chars

        var ex = await Assert.ThrowsAsync<AlbumValidationException>(() => Invite(email));

        Assert.Equal("email", ex.Field);
    }

    [Fact]
    public async Task NotOwner_NotFound()
    {
        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Invite("a@example.com", Guid.NewGuid()));

        Assert.Equal(AlbumContributionReason.NotFound, ex.Reason);
        Assert.Empty(_w.Events.Published);
    }

    [Fact]
    public async Task ClosedAlbum_Closed()
    {
        _w.Album.Status = AlbumStatus.Closed;

        var ex = await Assert.ThrowsAsync<AlbumContributionException>(() => Invite("a@example.com"));

        Assert.Equal(AlbumContributionReason.Closed, ex.Reason);
    }

    [Fact]
    public async Task NotIssued_NothingPublished()
    {
        _w.Store.InviteOutcome = AlbumInviteOutcome.Closed;

        await Assert.ThrowsAsync<AlbumContributionException>(() => Invite("a@example.com"));

        Assert.Empty(_w.Events.Published);
    }

    [Fact]
    public async Task Issued_ThirtyDays_EventCarriesIdsAndAddress_NoTokenText()
    {
        var result = await Invite("  Maria@Example.com ");

        var row = Assert.Single(_w.Store.Issued);
        Assert.Equal((row.Id, AlbumWorld.Now.UtcDateTime.AddDays(30)), (result.Id, result.ExpiresAtUtc));
        var envelope = Assert.Single(_w.Events.Published);
        Assert.Equal(EventType.AlbumContributorInvited, envelope.Type);
        var payload = JsonSerializer.SerializeToElement(envelope.Payload);
        Assert.Equal(["albumId", "contributorTokenId", "to"], payload.EnumerateObject().Select(p => p.Name));
        Assert.Equal("maria@example.com", payload.GetProperty("to").GetString());
        Assert.DoesNotContain(ContributorLinkToken.Create(row.Id, AlbumWorld.Key), payload.GetRawText(), StringComparison.Ordinal);
    }
}
