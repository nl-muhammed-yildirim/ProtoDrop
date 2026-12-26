using wa.domain;

namespace wa.domain.unit.Documents;

/// <summary>T-033-01-02 (D-40): retention period and the expiry marker keys.</summary>
public class DocumentRetentionTests
{
    [Fact]
    public void Days_Is90() => Assert.Equal(90, DocumentRetention.Days);

    [Fact]
    public void CutoffUtc_IsNowMinus90Days()
    {
        var now = new DateTime(2026, 12, 26, 3, 0, 0, DateTimeKind.Utc);

        Assert.Equal(now.AddDays(-90), DocumentRetention.CutoffUtc(now));
    }

    [Fact]
    public void Keys_FitJobKeyColumn()
    {
        var id = Guid.NewGuid();

        Assert.True(DocumentRetention.LinkExpiredKey("abcd2345", id).Length <= 64);
        Assert.True(DocumentRetention.OwnerExpiredKey(id, Guid.NewGuid()).Length <= 64);
    }

    [Fact]
    public void OwnerExpiredKey_DiffersPerOwnerAndDocument()
    {
        var doc = Guid.NewGuid();
        var owner = Guid.NewGuid();
        var key = DocumentRetention.OwnerExpiredKey(doc, owner);

        Assert.Equal(key, DocumentRetention.OwnerExpiredKey(doc, owner));
        Assert.NotEqual(key, DocumentRetention.OwnerExpiredKey(doc, Guid.NewGuid()));
        Assert.NotEqual(key, DocumentRetention.OwnerExpiredKey(Guid.NewGuid(), owner));
    }
}
