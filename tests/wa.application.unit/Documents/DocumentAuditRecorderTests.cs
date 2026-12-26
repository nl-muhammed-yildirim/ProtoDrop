using Microsoft.Extensions.Logging.Abstractions;
using wa.application.Telemetry;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-032-01 (AC-032-1, AC-032-5, EC-032-1, EC-032-2): the view recorder.</summary>
public class DocumentAuditRecorderTests
{
    private const string ChromeUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);
    private static readonly Guid Doc = Guid.NewGuid();

    private static (DocumentAuditRecorder Recorder, StubDocumentAuditStore Store) Make(bool answer = true)
    {
        var store = new StubDocumentAuditStore { ViewAnswer = answer };
        return (new DocumentAuditRecorder(store, new WaTelemetryReporter(NullLogger<WaTelemetryReporter>.Instance, new byte[32]), new ManualTimeProvider(Now)), store);
    }

    [Fact]
    public async Task Recipient_WithIpAndUa_StoresHashAndFamilyOnly() // AC-032-1, FR-032-3
    {
        var (recorder, store) = Make();
        var recipient = new DocumentRecipient { Id = Guid.NewGuid(), DocumentId = Doc, Address = "a@example.com", Order = 1 };

        Assert.True(await recorder.RecordViewAsync(Doc, recipient, "203.0.113.7", ChromeUa, CancellationToken.None));

        var (entry, recipientId) = Assert.Single(store.ViewCalls);
        Assert.Equal(recipient.Id, recipientId);
        Assert.Equal(AuditEntryType.Viewed, entry.Type);
        Assert.Equal("a@example.com", entry.ActorEmail);
        Assert.Equal(Now.UtcDateTime, entry.AtUtc);
        Assert.Matches("^[0-9a-f]{64}$", entry.IpHash);
        Assert.DoesNotContain("203.0.113.7", entry.IpHash);
        Assert.NotNull(entry.UserAgentFamily);
        Assert.NotEqual(ChromeUa, entry.UserAgentFamily);
    }

    [Fact]
    public async Task NullIp_NullHash_StillWritten() // EC-032-1
    {
        var (recorder, store) = Make();

        await recorder.RecordViewAsync(Doc, null, null, ChromeUa, CancellationToken.None);

        Assert.Null(Assert.Single(store.ViewCalls).Entry.IpHash);
    }

    [Fact]
    public async Task NullRecipient_AnonymousView() // EC-032-2
    {
        var (recorder, store) = Make();

        await recorder.RecordViewAsync(Doc, null, "203.0.113.7", null, CancellationToken.None);

        var (entry, recipientId) = Assert.Single(store.ViewCalls);
        Assert.Null(entry.ActorEmail);
        Assert.Null(recipientId);
    }

    [Fact]
    public async Task Duplicate_ReturnsFalse() // AC-032-5
    {
        var (recorder, _) = Make(answer: false);

        Assert.False(await recorder.RecordViewAsync(Doc, null, null, null, CancellationToken.None));
    }
}
