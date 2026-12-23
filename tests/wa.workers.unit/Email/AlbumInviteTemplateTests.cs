using Xunit;

namespace wa.workers.unit.Email;

/// <summary>US-035-02 (AC-035-3, FR-035-2): the album invite email states persistence once, in both bodies — same string as the en bundle key albums.share.persistent.</summary>
public class AlbumInviteTemplateTests
{
    private const string Persistent = "This link doesn't expire.";

    [Theory]
    [InlineData("en.html")]
    [InlineData("en.txt")]
    public void AlbumInviteBody_StatesTheLinkDoesNotExpire_Once(string file)
    {
        var body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Emails", "templates", "album-invite", file));
        Assert.Equal(1, body.Split(Persistent).Length - 1);
        Assert.DoesNotContain("{{ExpiryDays}}", body, StringComparison.Ordinal); // the transfer clock never applies (US-035-02 edge case)
    }
}
