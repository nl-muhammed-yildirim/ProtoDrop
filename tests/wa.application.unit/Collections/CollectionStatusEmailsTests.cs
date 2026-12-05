using System.Globalization;
using wa.application.UseCases.Collections;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>F-COL-005 (FR-029-2): the status → contributor email map and the durable dedup key.</summary>
public class CollectionStatusEmailsTests
{
    [Fact]
    public void Done_MapsTo_CollectionDone()
    {
        Assert.True(CollectionStatusEmails.TryGet(CollectionEntryStatus.Done, out var email));
        Assert.Equal("collection_done", email.Kind);
        Assert.Equal("collection-done", email.Folder);
        var subject = string.Format(CultureInfo.InvariantCulture, email.SubjectFormat, "X");
        Assert.Equal("Your submission to X is complete.", subject);
        Assert.DoesNotContain('!', email.SubjectFormat);
    }

    [Theory]
    [InlineData(CollectionEntryStatus.Received)]
    [InlineData(CollectionEntryStatus.Accepted)]
    [InlineData(CollectionEntryStatus.Declined)] // T-029-03 flips Declined (and Accepted) to mapped.
    public void OtherStatuses_HaveNoEmail_Yet(byte status)
    {
        Assert.False(CollectionStatusEmails.TryGet(status, out _));
    }

    [Fact]
    public void NotifiedJobKey_IsStableAndFitsJobKey()
    {
        var entry = Guid.NewGuid();
        var key = CollectionStatusEmails.NotifiedJobKey(entry, CollectionEntryStatus.Done);

        Assert.Equal(key, CollectionStatusEmails.NotifiedJobKey(entry, CollectionEntryStatus.Done));
        Assert.NotEqual(key, CollectionStatusEmails.NotifiedJobKey(entry, CollectionEntryStatus.Accepted));
        Assert.NotEqual(key, CollectionStatusEmails.NotifiedJobKey(Guid.NewGuid(), CollectionEntryStatus.Done));
        Assert.True(key.Length <= 64);
    }
}
