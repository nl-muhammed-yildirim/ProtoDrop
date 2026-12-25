using wa.application.UseCases.Documents;
using wa.domain;

namespace wa.application.unit.Documents;

/// <summary>US-030-01 (AC-030-3, AC-030-5): the sender's tracking view.</summary>
public class GetDocumentTrackingHandlerTests
{
    private static readonly Guid Owner = Guid.NewGuid();

    private static StubDocumentStore StoreWithDocument(byte firstStatus = DocumentRecipientStatus.Signed)
    {
        var doc = new Document { Id = Guid.NewGuid(), OwnerAppUserId = Owner, Title = "NDA", LinkId = "abcd2345", Status = DocumentStatus.Sending, CreatedAtUtc = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc) };
        DocumentRecipient R(int order, string email, byte status = DocumentRecipientStatus.Pending) => new() { Id = Guid.NewGuid(), DocumentId = doc.Id, Address = email, Order = order, Status = status };
        return new StubDocumentStore { Found = new DocumentWithRecipients(doc, [R(2, "b@example.com"), R(1, "a@example.com", firstStatus)]) };
    }

    private static Task<DocumentTrackingResult?> Run(StubDocumentStore store, Guid user, string? linkId, bool sign = true) =>
        new GetDocumentTrackingHandler(store, new StubSignPlan(sign)).Handle(new GetDocumentTrackingQuery(user, linkId), CancellationToken.None);

    [Fact]
    public async Task Owner_SeesSignersByOrder() // AC-030-3
    {
        var result = await Run(StoreWithDocument(), Owner, "abcd2345");

        Assert.NotNull(result);
        Assert.Equal("NDA", result.Title);
        Assert.Equal([1, 2], result.Signers.Select(s => s.Order));
        Assert.Equal(["a@example.com", "b@example.com"], result.Signers.Select(s => s.Email));
        Assert.Equal([DocumentRecipientStatus.Signed, DocumentRecipientStatus.Pending], result.Signers.Select(s => s.Status));
        Assert.Equal([SignerTurn.Signed, SignerTurn.Active], result.Signers.Select(s => s.Turn));
    }

    [Fact]
    public async Task DeclinedFirst_LaterSignersStopped()
    {
        var result = await Run(StoreWithDocument(DocumentRecipientStatus.Declined), Owner, "abcd2345");

        Assert.NotNull(result);
        Assert.Equal([SignerTurn.Declined, SignerTurn.Stopped], result.Signers.Select(s => s.Turn));
    }

    [Fact]
    public async Task ForeignOwner_Null()
    {
        Assert.Null(await Run(StoreWithDocument(), Guid.NewGuid(), "abcd2345"));
    }

    [Theory]
    [InlineData("zzzzzzzz")]
    [InlineData("bad")]
    [InlineData(null)]
    public async Task UnknownOrMalformedLink_Null(string? linkId)
    {
        Assert.Null(await Run(StoreWithDocument(), Owner, linkId));
    }

    [Fact]
    public async Task Free_Forbidden() // AC-030-5
    {
        await Assert.ThrowsAsync<DocumentForbiddenException>(() => Run(StoreWithDocument(), Owner, "abcd2345", sign: false));
    }
}
