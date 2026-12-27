using System.Text;
using wa.application.UseCases.Organizations;
using wa.domain.Transfers;

namespace wa.application.unit.Organizations;

/// <summary>US-040-03 (TA-4.1.4): the audit keyset cursor.</summary>
public class OrgAuditCursorTests
{
    [Fact]
    public void RoundTrip_UnspecifiedKind_IsStable()
    {
        var at = new DateTime(2026, 3, 4, 10, 0, 0, 123, DateTimeKind.Unspecified).AddTicks(4567);

        var (decodedAt, id) = OrgAuditCursor.Decode(OrgAuditCursor.Encode(at, 42));

        Assert.Equal(DateTime.SpecifyKind(at, DateTimeKind.Utc), decodedAt);
        Assert.Equal(DateTimeKind.Utc, decodedAt.Kind);
        Assert.Equal(42, id);
    }

    private static string B64(string s) => Convert.ToBase64String(Encoding.UTF8.GetBytes(s));

    [Theory]
    [InlineData("!!!not base64")]
    [InlineData("")]
    public void NotBase64_Throws(string raw) => Assert.Throws<CursorFormatException>(() => OrgAuditCursor.Decode(raw));

    [Fact]
    public void NoColon_Throws() => Assert.Throws<CursorFormatException>(() => OrgAuditCursor.Decode(B64("nocolon")));

    [Fact]
    public void BadTimestamp_Throws() => Assert.Throws<CursorFormatException>(() => OrgAuditCursor.Decode(B64("yesterday:5")));

    [Theory]
    [InlineData("abc")]
    [InlineData("0")]
    [InlineData("-3")]
    public void BadId_Throws(string id) => Assert.Throws<CursorFormatException>(() => OrgAuditCursor.Decode(B64($"2026-03-04T10:00:00.0000000Z:{id}")));
}
