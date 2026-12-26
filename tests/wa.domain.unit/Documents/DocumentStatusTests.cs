namespace wa.domain.unit.Documents;

/// <summary>US-030-01 (FR-030-2): the stored document / signer status bytes and their wire names.</summary>
public class DocumentStatusTests
{
    [Fact]
    public void DocumentStatus_ValuesMatchSpec()
    {
        Assert.Equal(0, DocumentStatus.Draft);
        Assert.Equal(1, DocumentStatus.Sending);
        Assert.Equal(2, DocumentStatus.Signed);
        Assert.Equal(3, DocumentStatus.Completed);
        Assert.Equal(4, DocumentStatus.Voided);
    }

    [Fact]
    public void DocumentStatus_WireNames()
    {
        Assert.Equal("draft", DocumentStatus.WireName(DocumentStatus.Draft));
        Assert.Equal("sending", DocumentStatus.WireName(DocumentStatus.Sending));
        Assert.Equal("signed", DocumentStatus.WireName(DocumentStatus.Signed));
        Assert.Equal("completed", DocumentStatus.WireName(DocumentStatus.Completed));
        Assert.Equal("voided", DocumentStatus.WireName(DocumentStatus.Voided));
    }

    [Fact]
    public void RecipientStatus_ValuesAndWireNames()
    {
        Assert.Equal(0, DocumentRecipientStatus.Pending);
        Assert.Equal(1, DocumentRecipientStatus.Signed);
        Assert.Equal(2, DocumentRecipientStatus.Declined);
        Assert.Equal("pending", DocumentRecipientStatus.WireName(DocumentRecipientStatus.Pending));
        Assert.Equal("signed", DocumentRecipientStatus.WireName(DocumentRecipientStatus.Signed));
        Assert.Equal("declined", DocumentRecipientStatus.WireName(DocumentRecipientStatus.Declined));
    }
}
