namespace wa.domain.unit.Documents;

/// <summary>US-031-04 (FR-031-4, AC-031-3, EC-031-1, EC-031-5): the pure signer page state rule.</summary>
public class SignerPageStatesTests
{
    private static DocumentRecipient R(int order, byte status = DocumentRecipientStatus.Pending, string? address = null) => new()
    {
        Id = Guid.NewGuid(),
        Order = order,
        Address = address ?? $"s{order}@example.com",
        Status = status,
    };

    [Fact]
    public void BothPending_FirstActive_SecondWaiting()
    {
        var a = R(1);
        var b = R(2);
        Assert.Equal(SignerPageState.Active, SignerPageStates.Resolve(DocumentStatus.Sending, [a, b], a.Id));
        Assert.Equal(SignerPageState.Waiting, SignerPageStates.Resolve(DocumentStatus.Sending, [a, b], b.Id));
    }

    [Fact]
    public void FirstSigned_FirstSigned_SecondActive()
    {
        var a = R(1, DocumentRecipientStatus.Signed);
        var b = R(2);
        Assert.Equal(SignerPageState.Signed, SignerPageStates.Resolve(DocumentStatus.Signed, [a, b], a.Id));
        Assert.Equal(SignerPageState.Active, SignerPageStates.Resolve(DocumentStatus.Signed, [a, b], b.Id));
    }

    [Fact]
    public void FirstDeclined_BothDeclined_SecondByStop()
    {
        var a = R(1, DocumentRecipientStatus.Declined);
        var b = R(2);
        Assert.Equal(SignerPageState.Declined, SignerPageStates.Resolve(DocumentStatus.Sending, [a, b], a.Id));
        Assert.Equal(SignerPageState.Declined, SignerPageStates.Resolve(DocumentStatus.Sending, [a, b], b.Id));
    }

    [Fact]
    public void Voided_BeatsEveryTurn() // EC-031-5
    {
        var a = R(1, DocumentRecipientStatus.Signed);
        var b = R(2);
        var c = R(3);
        foreach (var r in new[] { a, b, c })
            Assert.Equal(SignerPageState.Voided, SignerPageStates.Resolve(DocumentStatus.Voided, [a, b, c], r.Id));
    }

    [Fact]
    public void Draft_Null()
    {
        var a = R(1);
        Assert.Null(SignerPageStates.Resolve(DocumentStatus.Draft, [a], a.Id));
    }

    [Fact]
    public void UnknownRecipient_Null()
    {
        Assert.Null(SignerPageStates.Resolve(DocumentStatus.Sending, [R(1)], Guid.NewGuid()));
    }

    [Fact]
    public void SameAddressTwice_TwoStates() // EC-030-3
    {
        var a = R(1, address: "same@example.com");
        var b = R(2, address: "same@example.com");
        Assert.Equal(SignerPageState.Active, SignerPageStates.Resolve(DocumentStatus.Sending, [a, b], a.Id));
        Assert.Equal(SignerPageState.Waiting, SignerPageStates.Resolve(DocumentStatus.Sending, [a, b], b.Id));
    }

    [Fact]
    public void WireNames()
    {
        Assert.Equal("active", SignerPageStates.WireName(SignerPageState.Active));
        Assert.Equal("waiting", SignerPageStates.WireName(SignerPageState.Waiting));
        Assert.Equal("signed", SignerPageStates.WireName(SignerPageState.Signed));
        Assert.Equal("declined", SignerPageStates.WireName(SignerPageState.Declined));
        Assert.Equal("voided", SignerPageStates.WireName(SignerPageState.Voided));
        Assert.Throws<ArgumentOutOfRangeException>(() => SignerPageStates.WireName((SignerPageState)99));
    }
}
