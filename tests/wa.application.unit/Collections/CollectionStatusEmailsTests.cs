using System.Globalization;
using wa.application.UseCases.Collections;
using wa.domain;

namespace wa.application.unit.Collections;

/// <summary>F-COL-005 (FR-029-2/3/4): the status → contributor email map and the durable dedup key.</summary>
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
        Assert.Equal("", email.CtaQuery);
    }

    [Fact]
    public void Declined_MapsTo_CollectionDeclined_WithResubmit()
    {
        Assert.True(CollectionStatusEmails.TryGet(CollectionEntryStatus.Declined, out var email));
        Assert.Equal("collection_declined", email.Kind);
        Assert.Equal("collection-declined", email.Folder);
        Assert.Equal("Your submission to X was declined — you can resubmit.", string.Format(CultureInfo.InvariantCulture, email.SubjectFormat, "X"));
        Assert.Equal("?resubmit", email.CtaQuery);
    }

    [Fact]
    public void Accepted_MapsTo_CollectionAccepted_NoCta()
    {
        Assert.True(CollectionStatusEmails.TryGet(CollectionEntryStatus.Accepted, out var email));
        Assert.Equal("collection_accepted", email.Kind);
        Assert.Equal("collection-accepted", email.Folder);
        Assert.Equal("Your submission to X was accepted.", string.Format(CultureInfo.InvariantCulture, email.SubjectFormat, "X"));
        Assert.Equal("", email.CtaQuery);
    }

    [Fact]
    public void Received_HasNoEmail()
    {
        Assert.False(CollectionStatusEmails.TryGet(CollectionEntryStatus.Received, out _));
    }

    [Fact]
    public void NoSubject_HasExclamation()
    {
        foreach (var email in CollectionStatusEmails.All)
            Assert.DoesNotContain('!', email.SubjectFormat);
    }

    [Fact]
    public void NotifiedJobKey_Done_IsPerEntry_AndUnchangedFromT02()
    {
        var entry = Guid.NewGuid();
        var key = CollectionStatusEmails.NotifiedJobKey(entry, CollectionEntryStatus.Done, Guid.NewGuid());

        Assert.Equal($"collection-notify:{entry:n}:3", key);
        Assert.Equal(key, CollectionStatusEmails.NotifiedJobKey(entry, CollectionEntryStatus.Done, Guid.NewGuid()));
        Assert.NotEqual(key, CollectionStatusEmails.NotifiedJobKey(Guid.NewGuid(), CollectionEntryStatus.Done, Guid.Empty));
        Assert.True(key.Length <= 64);
    }

    [Theory]
    [InlineData(CollectionEntryStatus.Accepted)]
    [InlineData(CollectionEntryStatus.Declined)]
    public void NotifiedJobKey_Reversible_IsPerEvent(byte status)
    {
        var entry = Guid.NewGuid();
        var evt = Guid.NewGuid();
        var key = CollectionStatusEmails.NotifiedJobKey(entry, status, evt);

        Assert.Equal(key, CollectionStatusEmails.NotifiedJobKey(entry, status, evt));
        Assert.NotEqual(key, CollectionStatusEmails.NotifiedJobKey(entry, status, Guid.NewGuid()));
        Assert.StartsWith("collection-notify-event:", key, StringComparison.Ordinal);
        Assert.True(key.Length <= 64);
    }
}
