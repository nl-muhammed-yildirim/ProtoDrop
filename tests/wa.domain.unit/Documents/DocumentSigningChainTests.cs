namespace wa.domain.unit.Documents;

/// <summary>US-030-02 (FR-030-1, FR-030-5, EC-030-3): the pure sequential signing rule.</summary>
public class DocumentSigningChainTests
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
        var turns = DocumentSigningChain.Turns([a, b]);
        Assert.Equal(SignerTurn.Active, turns[a.Id]);
        Assert.Equal(SignerTurn.Waiting, turns[b.Id]);
        Assert.Same(a, DocumentSigningChain.Current([a, b]));
    }

    [Fact]
    public void FirstSigned_SecondActive()
    {
        var a = R(1, DocumentRecipientStatus.Signed);
        var b = R(2);
        var turns = DocumentSigningChain.Turns([a, b]);
        Assert.Equal(SignerTurn.Signed, turns[a.Id]);
        Assert.Equal(SignerTurn.Active, turns[b.Id]);
        Assert.Same(b, DocumentSigningChain.Current([a, b]));
    }

    [Fact]
    public void FirstDeclined_ChainStops()
    {
        var a = R(1, DocumentRecipientStatus.Declined);
        var b = R(2);
        var c = R(3);
        var turns = DocumentSigningChain.Turns([a, b, c]);
        Assert.Equal(SignerTurn.Declined, turns[a.Id]);
        Assert.Equal(SignerTurn.Stopped, turns[b.Id]);
        Assert.Equal(SignerTurn.Stopped, turns[c.Id]);
        Assert.Null(DocumentSigningChain.Current([a, b, c]));
    }

    [Fact]
    public void OneSigner_Pending_IsActive()
    {
        var a = R(1);
        Assert.Equal(SignerTurn.Active, DocumentSigningChain.Turns([a])[a.Id]);
        Assert.Same(a, DocumentSigningChain.Current([a]));
    }

    [Fact]
    public void AllSigned_NoCurrent_Complete()
    {
        var list = new[] { R(1, DocumentRecipientStatus.Signed), R(2, DocumentRecipientStatus.Signed) };
        Assert.Null(DocumentSigningChain.Current(list));
        Assert.True(DocumentSigningChain.IsComplete(list));
    }

    [Fact]
    public void Empty_NoCurrent_NotComplete()
    {
        Assert.Null(DocumentSigningChain.Current([]));
        Assert.False(DocumentSigningChain.IsComplete([]));
    }

    [Fact]
    public void NotAllSigned_NotComplete()
    {
        Assert.False(DocumentSigningChain.IsComplete([R(1, DocumentRecipientStatus.Signed), R(2)]));
    }

    [Fact]
    public void OrderComesFromOrderNotListPosition()
    {
        var a = R(1);
        var b = R(2);
        var turns = DocumentSigningChain.Turns([b, a]);
        Assert.Equal(SignerTurn.Active, turns[a.Id]);
        Assert.Equal(SignerTurn.Waiting, turns[b.Id]);
        Assert.Same(a, DocumentSigningChain.Current([b, a]));
    }

    [Fact]
    public void SameAddressTwice_TurnIsPerRecipient()
    {
        var a = R(1, address: "same@example.com");
        var b = R(2, address: "same@example.com");
        var turns = DocumentSigningChain.Turns([a, b]);
        Assert.Equal(2, turns.Count);
        Assert.Equal(SignerTurn.Active, turns[a.Id]);
        Assert.Equal(SignerTurn.Waiting, turns[b.Id]);
    }

    [Fact]
    public void WireName_CoversEveryTurn()
    {
        foreach (var turn in Enum.GetValues<SignerTurn>())
            Assert.NotEqual("unknown", DocumentSigningChain.WireName(turn));
        Assert.Equal("active", DocumentSigningChain.WireName(SignerTurn.Active));
        Assert.Equal("stopped", DocumentSigningChain.WireName(SignerTurn.Stopped));
    }
}
