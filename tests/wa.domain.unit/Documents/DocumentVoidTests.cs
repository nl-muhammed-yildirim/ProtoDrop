namespace wa.domain.unit.Documents;

/// <summary>US-030-04 (FR-030-7, EC-030-4): who may void a document.</summary>
public class DocumentVoidTests
{
    private static DocumentRecipient R(int order, byte status) => new()
    {
        Id = Guid.NewGuid(),
        Order = order,
        Address = $"s{order}@example.com",
        Status = status,
    };

    [Theory]
    [InlineData(DocumentStatus.Draft, false)]
    [InlineData(DocumentStatus.Sending, true)]
    [InlineData(DocumentStatus.Signed, true)]
    [InlineData(DocumentStatus.Completed, false)]
    [InlineData(DocumentStatus.Voided, false)]
    public void IsInFlight_SendingAndSignedOnly(byte status, bool expected) =>
        Assert.Equal(expected, DocumentStatus.IsInFlight(status));

    [Fact]
    public void CanVoid_SendingWithPending_True() => // AC-030-4 setup: signer 2 pending
        Assert.True(DocumentVoid.CanVoid(DocumentStatus.Sending, [R(1, DocumentRecipientStatus.Pending), R(2, DocumentRecipientStatus.Pending)]));

    [Fact]
    public void CanVoid_SignedWithSecondPending_True() =>
        Assert.True(DocumentVoid.CanVoid(DocumentStatus.Signed, [R(1, DocumentRecipientStatus.Signed), R(2, DocumentRecipientStatus.Pending)]));

    [Fact]
    public void CanVoid_Completed_False() => // EC-030-4
        Assert.False(DocumentVoid.CanVoid(DocumentStatus.Completed, [R(1, DocumentRecipientStatus.Signed), R(2, DocumentRecipientStatus.Signed)]));

    [Fact]
    public void CanVoid_Voided_False() =>
        Assert.False(DocumentVoid.CanVoid(DocumentStatus.Voided, [R(1, DocumentRecipientStatus.Pending)]));

    [Fact]
    public void CanVoid_Draft_False() =>
        Assert.False(DocumentVoid.CanVoid(DocumentStatus.Draft, [R(1, DocumentRecipientStatus.Pending)]));

    [Fact]
    public void CanVoid_AnyDeclined_False() =>
        Assert.False(DocumentVoid.CanVoid(DocumentStatus.Sending, [R(1, DocumentRecipientStatus.Declined), R(2, DocumentRecipientStatus.Pending)]));

    [Fact]
    public void CanVoid_NoPending_False() =>
        Assert.False(DocumentVoid.CanVoid(DocumentStatus.Signed, [R(1, DocumentRecipientStatus.Signed)]));
}
