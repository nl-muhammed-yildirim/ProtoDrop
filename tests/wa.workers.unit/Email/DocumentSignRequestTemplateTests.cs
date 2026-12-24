using Xunit;

namespace wa.workers.unit.Email;

/// <summary>US-030-01: the signing request email carries every placeholder the handler fills, in both bodies, and no transfer expiry clock.</summary>
public class DocumentSignRequestTemplateTests
{
    [Theory]
    [InlineData("en.html")]
    [InlineData("en.txt")]
    public void SignRequestBody_HasAllPlaceholders_AndNoExpiryClock(string file)
    {
        var body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Emails", "templates", "document-sign-request", file));

        Assert.Contains("{{DocumentTitle}}", body, StringComparison.Ordinal);
        Assert.Contains("{{SenderName}}", body, StringComparison.Ordinal);
        Assert.Contains("{{CtaUrl}}", body, StringComparison.Ordinal);
        Assert.Contains("{{UnsubscribeUrl}}", body, StringComparison.Ordinal);
        Assert.DoesNotContain("{{ExpiryDays}}", body, StringComparison.Ordinal);
    }
}
