using wa.domain;

namespace wa.domain.unit.Documents;

/// <summary>US-032-01 (FR-032-1/2): audit entry factories and the view-dedup predicate.</summary>
public class AuditEntryTests
{
    private static readonly Guid Doc = Guid.NewGuid();
    private static readonly DateTime T0 = new(2026, 12, 25, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TypeBytes_AndWireNames() // FR-032-1
    {
        Assert.Equal([0, 1, 2, 3], new[] { AuditEntryType.Viewed, AuditEntryType.Signed, AuditEntryType.Declined, AuditEntryType.Voided });
        Assert.Equal(["viewed", "signed", "declined", "voided", "unknown"], new byte[] { 0, 1, 2, 3, 9 }.Select(AuditEntryType.WireName));
    }

    [Fact]
    public void Viewed_Anonymous_HasNoActorIpOrMeta() // EC-032-1, EC-032-2
    {
        var e = AuditEntry.Viewed(Doc, null, null, null, null, T0);

        Assert.Equal(AuditEntryType.Viewed, e.Type);
        Assert.Null(e.ActorEmail);
        Assert.Null(e.IpHash);
        Assert.Null(e.MetaJson);
    }

    [Fact]
    public void Viewed_WithRecipient_CarriesRecipientIdInMeta()
    {
        var id = Guid.NewGuid();
        var e = AuditEntry.Viewed(Doc, id, "a@example.com", "h", "Chrome", T0);

        Assert.Equal("{\"recipientId\":\"" + id.ToString("n") + "\"}", e.MetaJson);
        Assert.Equal("a@example.com", e.ActorEmail);
    }

    [Fact]
    public void SignedAndDeclined_CarryActorAndMeta() // AC-032-2
    {
        var id = Guid.NewGuid();
        var s = AuditEntry.Signed(Doc, id, "a@example.com", null, null, T0);
        var d = AuditEntry.Declined(Doc, id, "a@example.com", null, null, T0);

        Assert.Equal(AuditEntryType.Signed, s.Type);
        Assert.Equal(AuditEntryType.Declined, d.Type);
        Assert.Equal("a@example.com", s.ActorEmail);
        Assert.Contains(id.ToString("n"), d.MetaJson);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void SignedAndDeclined_BlankEmail_Throw(string email) // EC-032-2
    {
        Assert.Throws<ArgumentException>(() => AuditEntry.Signed(Doc, Guid.NewGuid(), email, null, null, T0));
        Assert.Throws<ArgumentException>(() => AuditEntry.Declined(Doc, Guid.NewGuid(), email, null, null, T0));
    }

    [Fact]
    public void Voided_ActorIsSender() // AC-032-4
    {
        var e = AuditEntry.Voided(Doc, "owner@example.com", T0);

        Assert.Equal(AuditEntryType.Voided, e.Type);
        Assert.Equal("owner@example.com", e.ActorEmail);
        Assert.Null(e.MetaJson);
        Assert.Throws<ArgumentException>(() => AuditEntry.Voided(Doc, " ", T0));
    }

    [Fact]
    public void IsWithinViewWindow_Boundaries() // AC-032-5
    {
        Assert.True(AuditEntry.IsWithinViewWindow(T0, T0.AddMinutes(1)));
        Assert.True(AuditEntry.IsWithinViewWindow(T0, T0.AddHours(23).AddMinutes(59)));
        Assert.False(AuditEntry.IsWithinViewWindow(T0, T0.AddHours(24)));
    }
}
