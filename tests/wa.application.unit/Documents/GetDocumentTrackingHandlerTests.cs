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

    private static Task<DocumentTrackingResult?> Run(StubDocumentStore store, Guid user, string? linkId, bool sign = true, StubDocumentAuditStore? audit = null) =>
        new GetDocumentTrackingHandler(store, audit ?? new(), new StubSignPlan(sign)).Handle(new GetDocumentTrackingQuery(user, linkId), CancellationToken.None);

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
    public async Task DeclinedSigner_CarriesReason() // US-031-03
    {
        var store = StoreWithDocument(DocumentRecipientStatus.Declined);
        store.Found!.Recipients.First(r => r.Order == 1).DeclineReason = "Wrong name";

        var result = await Run(store, Owner, "abcd2345");

        Assert.NotNull(result);
        Assert.Equal(["Wrong name", null], result.Signers.Select(s => s.DeclineReason));
    }

    [Fact]
    public async Task SignedSigner_CarriesMethod_PendingGhostRowIgnored() // US-033-03 UI note
    {
        var store = StoreWithDocument();
        var order1 = store.Found!.Recipients.Single(r => r.Order == 1);
        var order2 = store.Found.Recipients.Single(r => r.Order == 2);
        store.SignMethods[order1.Id] = SignMethod.Upload;
        store.SignMethods[order2.Id] = SignMethod.Draw;

        var result = await Run(store, Owner, "abcd2345");

        Assert.NotNull(result);
        Assert.Equal(["upload", null], result.Signers.Select(s => s.Method));
    }

    [Fact]
    public async Task NoSignatures_MethodNull()
    {
        var result = await Run(StoreWithDocument(), Owner, "abcd2345");

        Assert.NotNull(result);
        Assert.All(result.Signers, s => Assert.Null(s.Method));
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

    [Fact]
    public async Task Activity_OldestFirst_TypeActorTime() // AC-032-3, AC-032-4
    {
        var store = StoreWithDocument();
        var doc = store.Found!.Document;
        var r1 = store.Found.Recipients.Single(r => r.Order == 1);
        var t = new DateTime(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);
        var audit = new StubDocumentAuditStore();
        audit.Entries.Add(AuditEntry.Voided(doc.Id, "owner@example.com", t.AddMinutes(2)));
        audit.Entries.Add(AuditEntry.Viewed(doc.Id, r1.Id, r1.Address, "h", "Chrome", t));
        audit.Entries.Add(AuditEntry.Signed(doc.Id, r1.Id, r1.Address, "h", "Chrome", t.AddMinutes(1)));
        audit.Entries.Add(AuditEntry.Voided(Guid.NewGuid(), "other@example.com", t));

        var result = await Run(store, Owner, "abcd2345", audit: audit);

        Assert.NotNull(result);
        Assert.Equal([AuditEntryType.Viewed, AuditEntryType.Signed, AuditEntryType.Voided], result.Activity.Select(a => a.Type));
        Assert.Equal(["a@example.com", "a@example.com", "owner@example.com"], result.Activity.Select(a => a.ActorEmail));
        Assert.Equal([t, t.AddMinutes(1), t.AddMinutes(2)], result.Activity.Select(a => a.AtUtc));
    }

    [Fact]
    public void Activity_RecordHasNoIpMember() // AC-032-3
    {
        var names = typeof(DocumentTrackingActivity).GetProperties().Select(p => p.Name).ToList();

        Assert.DoesNotContain(names, n => n.Contains("Ip", StringComparison.Ordinal) || n.Contains("Hash", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ForeignOwner_DoesNotReadAudit()
    {
        var store = StoreWithDocument();
        var audit = new StubDocumentAuditStore();
        audit.Entries.Add(AuditEntry.Voided(store.Found!.Document.Id, "owner@example.com", DateTime.UtcNow));

        Assert.Null(await Run(store, Guid.NewGuid(), "abcd2345", audit: audit));
    }
}
