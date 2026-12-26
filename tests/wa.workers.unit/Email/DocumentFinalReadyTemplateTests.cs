using Xunit;

namespace wa.workers.unit.Email;

/// <summary>US-033-02: the final-ready email carries every placeholder the handler fills, one call-to-action and no exclamation point.</summary>
public class DocumentFinalReadyTemplateTests
{
    [Theory]
    [InlineData("en.html")]
    [InlineData("en.txt")]
    public void FinalReadyBody_HasAllPlaceholders_OneCta_NoExclamation(string file)
    {
        var body = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Emails", "templates", "document-final-ready", file));

        Assert.Contains("{{DocumentTitle}}", body, StringComparison.Ordinal);
        Assert.Contains("{{SignerList}}", body, StringComparison.Ordinal);
        Assert.Contains("{{CtaUrl}}", body, StringComparison.Ordinal);
        Assert.Contains("{{UnsubscribeUrl}}", body, StringComparison.Ordinal);
        Assert.Equal(1, body.Split("{{CtaUrl}}", StringSplitOptions.None).Length - 1);

        var text = body.StartsWith("<!DOCTYPE", StringComparison.Ordinal) ? body["<!DOCTYPE".Length..] : body;
        Assert.DoesNotContain('!', text);
    }
}
