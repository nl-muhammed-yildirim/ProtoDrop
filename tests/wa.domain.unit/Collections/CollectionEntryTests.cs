using wa.domain;

namespace wa.domain.unit.Collections;

/// <summary>US-026-01 (FR-026-6): the entry status bytes and the FileItem single-parent rule.</summary>
public class CollectionEntryTests
{
    [Fact]
    public void StatusBytes_AreZeroToThree()
    {
        Assert.Equal(0, CollectionEntryStatus.Received);
        Assert.Equal(1, CollectionEntryStatus.Accepted);
        Assert.Equal(2, CollectionEntryStatus.Declined);
        Assert.Equal(3, CollectionEntryStatus.Done);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    public void FileItem_HasSingleParent_IsXor(bool transfer, bool entry, bool expected)
    {
        var file = new FileItem
        {
            TransferId = transfer ? Guid.NewGuid() : null,
            CollectionEntryId = entry ? Guid.NewGuid() : null
        };

        Assert.Equal(expected, file.HasSingleParent);
    }
}
