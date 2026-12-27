using System.Text;
using wa.application.UseCases.Organizations;

namespace wa.application.unit.Organizations;

/// <summary>US-040-03 (FR-040-7, RFC 4180): the audit CSV writer.</summary>
public class OrgAuditCsvTests
{
    private static async IAsyncEnumerable<OrgAuditRow> Stream(params OrgAuditRow[] rows)
    {
        foreach (var r in rows) yield return r;
        await Task.CompletedTask;
    }

    private static async Task<byte[]> Render(params OrgAuditRow[] rows)
    {
        using var ms = new MemoryStream();
        await OrgAuditCsv.WriteAsync(ms, Stream(rows), CancellationToken.None);
        return ms.ToArray();
    }

    private static string Body(byte[] bytes) => Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);

    [Fact]
    public async Task EmptyStream_IsBomHeaderCrlf()
    {
        var bytes = await Render();

        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        Assert.Equal("atUtc,actorEmail,action,entityType,entityId,ipHash,details\r\n", Body(bytes));
    }

    [Fact]
    public async Task Row_EveryLineEndsWithCrlf_AtUtcHasZ_NullIsEmpty()
    {
        var row = new OrgAuditRow(1, new DateTime(2026, 3, 4, 10, 0, 0, DateTimeKind.Unspecified), null, null, null, "org.created", "organization", null, null, null);

        var text = Body(await Render(row));

        Assert.Equal(OrgAuditCsv.Header + "\r\n2026-03-04T10:00:00.0000000Z,,org.created,organization,,,\r\n", text);
    }

    [Fact]
    public async Task EntityId_Is32Hex()
    {
        var text = Body(await Render(StubAuditStore.Row(1)));

        Assert.Contains(",11111111111111111111111111111111,hash,", text);
    }

    [Fact]
    public void Details_AlwaysQuoted_QuotesDoubled_NewlineKept()
    {
        var line = OrgAuditCsv.Line(StubAuditStore.Row(1, details: "{\"a\":\"x,\"y\"\n z\"}"));

        Assert.EndsWith(",\"{\"\"a\"\":\"\"x,\"\"y\"\"\n z\"\"}\"", line);
    }

    [Fact]
    public void Details_EmptyObject_IsQuoted() =>
        Assert.EndsWith(",\"{}\"", OrgAuditCsv.Line(StubAuditStore.Row(1, details: "{}")));

    [Fact]
    public void CommaInEmail_IsQuoted() =>
        Assert.Contains(",\"a,b@x.test\",", OrgAuditCsv.Line(StubAuditStore.Row(1, email: "a,b@x.test")));

    [Theory]
    [InlineData("=cmd|x", "'=cmd|x")]
    [InlineData("+1", "'+1")]
    [InlineData("-1", "'-1")]
    [InlineData("@SUM(A1)", "'@SUM(A1)")]
    [InlineData("\tx", "'\tx")]
    [InlineData("\rx", "\"'\rx\"")]
    public void FormulaStarters_AreNeutralised(string email, string cell) =>
        Assert.Contains("," + cell + ",", OrgAuditCsv.Line(StubAuditStore.Row(1, email: email)));

    [Fact]
    public void OrdinaryValue_IsNotPrefixed() =>
        Assert.Contains(",a@x.test,", OrgAuditCsv.Line(StubAuditStore.Row(1)));
}
