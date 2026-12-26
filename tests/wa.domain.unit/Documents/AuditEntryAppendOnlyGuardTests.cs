using System.Text.RegularExpressions;

namespace wa.domain.unit.Documents;

/// <summary>US-032-02 (FR-032-1): source guard. Nothing under src/ (except Migrations) may UPDATE/MERGE/TRUNCATE dbo.AuditEntry; DELETE only at a sanctioned site.</summary>
public class AuditEntryAppendOnlyGuardTests
{
    // Raw SQL that rewrites or wipes rows: never allowed.
    private static readonly Regex RawSqlNever = new(
        @"\b(?:UPDATE(?:\s+TOP\s*\(\s*[^)]+\)(?:\s+PERCENT)?)?|MERGE(?:\s+INTO)?|TRUNCATE\s+TABLE)\s+(?:\[?dbo\]?\s*\.\s*)?\[?AuditEntry\]?(?!\w)"
        + @"|\bUPDATE(?:\s+TOP\s*\(\s*[^)]+\)(?:\s+PERCENT)?)?\s+\[?\w+\]?\s+SET\b[^;]*?\b(?:FROM|JOIN)\s+(?:\[?dbo\]?\s*\.\s*)?\[?AuditEntry\]?(?!\w)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Raw SQL delete: only at a sanctioned site.
    private static readonly Regex RawSqlDelete = new(
        @"\bDELETE(?:\s+TOP\s*\(\s*[^)]+\)(?:\s+PERCENT)?)?(?:\s+\w+)?(?:\s+FROM)?\s+(?:\[?dbo\]?\s*\.\s*)?\[?AuditEntry\]?(?!\w)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex EfNever = new(
        @"Set<AuditEntry>\(\)[^;]*?\.(?:ExecuteUpdate(?:Async)?|UpdateRange|Update|AttachRange|Attach)\s*[<(]",
        RegexOptions.Compiled);

    // Any bulk ExecuteUpdate in a file that mentions AuditEntry (the DbSet may reach it through a variable).
    private static readonly Regex EfExecuteUpdate = new(@"\bExecuteUpdate(?:Async)?\b", RegexOptions.Compiled);

    // Any bulk ExecuteDelete in a file that mentions AuditEntry (same variable-indirection gap as ExecuteUpdate).
    private static readonly Regex EfExecuteDelete = new(@"\bExecuteDelete(?:Async)?\b", RegexOptions.Compiled);

    private static readonly Regex EfDelete = new(
        @"Set<AuditEntry>\(\)[^;]*?\.(?:ExecuteDelete(?:Async)?|RemoveRange|Remove)\s*[<(]",
        RegexOptions.Compiled);

    /// <summary>Closed list of files that may DELETE audit rows. The D-40 retention purge is listed (T-033-01-02); only the EC-032-4 signer erasure may still be added, with its task id.</summary>
    private static readonly string[] SanctionedDeleteSites =
    [
        "src/wa.infrastructure/Persistence/DocumentRetentionStore.cs", // T-033-01-02: D-40 retention purge
    ];

    [Fact]
    public void NoAuditEntryUpdateOrDelete_InBackendSource()
    {
        var root = FindRepoRoot();
        var hits = new List<string>();

        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.Split('/').Any(s => s is "bin" or "obj" or "Migrations")) continue;

            var text = Blank(File.ReadAllText(file));
            var sanctioned = SanctionedDeleteSites.Contains(relative);
            foreach (var regex in NeverRegexes(text))
                foreach (Match m in regex.Matches(text)) hits.Add($"{relative}:{LineOf(text, m.Index)}");
            if (!sanctioned)
                foreach (var regex in DeleteRegexes(text))
                    foreach (Match m in regex.Matches(text)) hits.Add($"{relative}:{LineOf(text, m.Index)}");
        }

        Assert.True(hits.Count == 0, "AuditEntry is append-only (US-032-02): no UPDATE/DELETE outside migrations and SanctionedDeleteSites:\n" + string.Join("\n", hits));
    }

    [Fact]
    public void SanctionedDeleteSites_Exist()
    {
        var root = FindRepoRoot();
        Assert.All(SanctionedDeleteSites, site => Assert.True(File.Exists(Path.Combine(root, site)), $"Stale SanctionedDeleteSites entry: {site}"));
    }

    [Theory]
    [InlineData("UPDATE dbo.AuditEntry SET ActorEmail = NULL", "never")]
    [InlineData("update [dbo].[AuditEntry] set x = 1", "never")]
    [InlineData("TRUNCATE TABLE dbo.AuditEntry", "never")]
    [InlineData("MERGE INTO dbo.AuditEntry AS t", "never")]
    [InlineData("db.Set<AuditEntry>().Where(e => e.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(e => e.ActorEmail, (string?)null), ct)", "never")]
    [InlineData("db.Set<AuditEntry>().Update(entry)", "never")]
    [InlineData("UPDATE a SET a.ActorEmail = NULL FROM dbo.AuditEntry a", "never")]
    [InlineData("UPDATE TOP (100) dbo.AuditEntry SET x = 1", "never")]
    [InlineData("var q = db.Set<AuditEntry>(); q.ExecuteUpdateAsync(s => s, ct)", "never")]
    [InlineData("UPDATE TOP (@n) dbo.AuditEntry SET x = 1", "never")]
    [InlineData("UPDATE a SET a.ActorEmail = NULL FROM dbo.Document d JOIN dbo.AuditEntry a ON a.DocumentId = d.Id", "never")]
    [InlineData("DELETE FROM dbo.AuditEntry WHERE DocumentId = @d", "delete")]
    [InlineData("DELETE TOP (@batch) FROM dbo.AuditEntry", "delete")]
    [InlineData("DELETE TOP ({batch}) FROM dbo.AuditEntry", "delete")]
    [InlineData("DELETE TOP (10) PERCENT FROM dbo.AuditEntry", "delete")]
    [InlineData("var q = db.Set<AuditEntry>(); q.Where(e => e.Id == 1).ExecuteDeleteAsync(ct)", "delete")]
    [InlineData("db.Set<Document>().ExecuteDeleteAsync(ct)", "none")]
    [InlineData("DELETE a FROM dbo.AuditEntry a", "delete")]
    [InlineData("DELETE dbo.AuditEntry", "delete")]
    [InlineData("DELETE TOP (100) FROM dbo.AuditEntry", "delete")]
    [InlineData("db.Set<AuditEntry>().Where(e => e.DocumentId == id).ExecuteDeleteAsync(ct)", "delete")]
    [InlineData("db.Set<AuditEntry>().RemoveRange(rows)", "delete")]
    [InlineData("INSERT INTO dbo.AuditEntry (DocumentId) SELECT @d", "none")]
    [InlineData("SELECT 1 FROM dbo.AuditEntry WITH (UPDLOCK, HOLDLOCK)", "none")]
    [InlineData("db.Set<AuditEntry>().Add(entry)", "none")]
    [InlineData("db.Set<AuditEntry>().AsNoTracking().Where(e => e.DocumentId == id).ToListAsync(ct)", "none")]
    [InlineData("UPDATE dbo.AuditEntryArchive SET x = 1", "none")]
    [InlineData("DELETE FROM dbo.Document WHERE Id = @d", "none")]
    [InlineData("db.Set<Document>().ExecuteUpdateAsync(s => s, ct)", "none")]
    public void Classify_Samples(string code, string expected) => Assert.Equal(expected, Classify(code));

    private static IEnumerable<Regex> NeverRegexes(string text)
    {
        yield return RawSqlNever;
        yield return EfNever;
        if (text.Contains("AuditEntry", StringComparison.Ordinal)) yield return EfExecuteUpdate;
    }

    private static IEnumerable<Regex> DeleteRegexes(string text)
    {
        yield return RawSqlDelete;
        yield return EfDelete;
        if (text.Contains("AuditEntry", StringComparison.Ordinal)) yield return EfExecuteDelete;
    }

    internal static string Classify(string code)
    {
        if (NeverRegexes(code).Any(r => r.IsMatch(code))) return "never";
        if (DeleteRegexes(code).Any(r => r.IsMatch(code))) return "delete";
        return "none";
    }

    /// <summary>Blanks full-line comments, keeping line numbers.</summary>
    internal static string Blank(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var t = lines[i].TrimStart();
            if (t.StartsWith("//", StringComparison.Ordinal) || t.StartsWith("/*", StringComparison.Ordinal) || t.StartsWith('*')) lines[i] = string.Empty;
        }
        return string.Join('\n', lines);
    }

    private static int LineOf(string text, int index) => text.Take(index).Count(c => c == '\n') + 1;

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("global.json not found above " + AppContext.BaseDirectory);
    }
}
