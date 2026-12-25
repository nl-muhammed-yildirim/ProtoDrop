using System.Text;
using wa.application.Telemetry;
using wa.application.unit.Telemetry;
using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-031-03 (FR-031-6, AC-031-5): the decline use case.</summary>
public class DeclineDocumentHandlerTests
{
    private static readonly SignerLinkTokens Tokens = new(Encoding.UTF8.GetBytes("k"));
    private static readonly DateTimeOffset Now = new(2026, 12, 25, 10, 0, 0, TimeSpan.Zero);

    private readonly RecordingLogger _logger = new();
    private readonly Document _doc = new() { Id = Guid.NewGuid(), OwnerAppUserId = Guid.NewGuid(), Title = "NDA", LinkId = "abcd2345", Status = DocumentStatus.Sending };
    private readonly DocumentRecipient _first;
    private readonly DocumentRecipient _second;
    private readonly StubDocumentStore _store;

    public DeclineDocumentHandlerTests()
    {
        _first = new() { Id = Guid.NewGuid(), DocumentId = _doc.Id, Address = "first@example.com", Order = 1 };
        _second = new() { Id = Guid.NewGuid(), DocumentId = _doc.Id, Address = "second@example.com", Order = 2 };
        _store = new StubDocumentStore { Found = new DocumentWithRecipients(_doc, [_first, _second]) };
    }

    private Task<DeclineDocumentResult?> Run(DocumentRecipient r, string? reason, string? linkId = "abcd2345", string? token = null)
    {
        var handler = new DeclineDocumentHandler(_store, Tokens, new WaTelemetryReporter(_logger, new byte[32]), new ManualTimeProvider(Now));
        return handler.Handle(new DeclineDocumentCommand(linkId, token ?? Tokens.Create(r.Id), reason, "203.0.113.7", "Mozilla/5.0"), CancellationToken.None);
    }

    [Fact]
    public async Task ActiveSigner_WithReason_DeclinesWithTrimmedReason_AuditDeclined_TelemetryOnce() // AC1
    {
        var r = await Run(_first, "  Wrong name  ");

        Assert.NotNull(r);
        Assert.True(r.Created);
        var attempt = Assert.Single(_store.DeclineAttempts);
        Assert.Equal("Wrong name", attempt.Reason);
        Assert.Equal(AuditEntryType.Declined, attempt.Audit.Type);
        Assert.Equal("first@example.com", attempt.Audit.ActorEmail);
        Assert.Equal(Now.UtcDateTime, attempt.Audit.AtUtc);
        Assert.Single(_logger.Entries, e => e.RenderedText == $"document_declined {_doc.Id:n}");
        Assert.DoesNotContain(_logger.Entries, e => e.RenderedText.Contains("Wrong name"));
    }

    [Theory] // AC2
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task BlankOrNullReason_StoresNull(string? reason)
    {
        await Run(_first, reason);

        Assert.Null(Assert.Single(_store.DeclineAttempts).Reason);
    }

    [Fact]
    public async Task Reason200_Accepted()
    {
        await Run(_first, new string('x', DocumentRecipient.DeclineReasonMaxLength));

        Assert.Single(_store.DeclineAttempts);
    }

    [Fact]
    public async Task ReasonOver200_ThrowsValidation_NothingStored()
    {
        await Assert.ThrowsAsync<DocumentValidationException>(() => Run(_first, new string('x', DocumentRecipient.DeclineReasonMaxLength + 1)));

        Assert.Empty(_store.DeclineAttempts);
    }

    [Fact]
    public async Task AlreadyDeclined_Returns_NotCreated_NoStoreCall_NoTelemetry() // terminal
    {
        _first.Status = DocumentRecipientStatus.Declined;

        var r = await Run(_first, new string('x', 500));

        Assert.NotNull(r);
        Assert.False(r.Created);
        Assert.Empty(_store.DeclineAttempts);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task SecondSignerWhileFirstPending_ThrowsSignStateChanged()
    {
        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_second, null));
    }

    [Fact]
    public async Task SignedSigner_ThrowsSignStateChanged()
    {
        _first.Status = DocumentRecipientStatus.Signed;

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_first, null));
    }

    [Fact]
    public async Task VoidedDocument_ThrowsSignStateChanged()
    {
        _doc.Status = DocumentStatus.Voided;

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_first, null));
    }

    [Fact]
    public async Task StoreStateChanged_Throws()
    {
        _store.NextDecline = DeclineOutcome.StateChanged;

        await Assert.ThrowsAsync<SignStateChangedException>(() => Run(_first, null));
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task StoreAlreadyDeclined_NotCreated_NoTelemetry()
    {
        _store.NextDecline = DeclineOutcome.AlreadyDeclined;

        var r = await Run(_first, null);

        Assert.NotNull(r);
        Assert.False(r.Created);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task BadToken_Null() => Assert.Null(await Run(_first, null, token: "nope"));

    [Fact]
    public async Task MalformedLink_Null() => Assert.Null(await Run(_first, null, linkId: "x"));

    [Fact]
    public async Task UnknownDocument_Null() => Assert.Null(await Run(_first, null, linkId: "zzzz2345"));
}
