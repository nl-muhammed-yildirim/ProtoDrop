using wa.domain;
using wa.domain.Collections;

namespace wa.domain.unit.Collections;

/// <summary>US-027-04: relevance rank, deterministic result order and status-filter parsing.</summary>
public class EntrySearchTests
{
    [Fact]
    public void Rank_ExactEmail_CaseInsensitive_Is3() =>
        Assert.Equal(3, EntrySearch.Rank("maria@x.com", "Someone", "Maria@X.com"));

    [Fact]
    public void Rank_ExactEmailAndNameMatch_Is3() =>
        Assert.Equal(3, EntrySearch.Rank("maria@x.com", "maria@x.com fan", "maria@x.com"));

    [Fact]
    public void Rank_NameContains_CaseInsensitive_Is2() =>
        Assert.Equal(2, EntrySearch.Rank("maria", "Anna MARIA K.", "other@x.com"));

    [Fact]
    public void Rank_EmailPartial_Is1() =>
        Assert.Equal(1, EntrySearch.Rank("maria", "John", "anna.maria@x.com"));

    [Fact]
    public void Rank_NoMatch_Or_Anonymous_Is0()
    {
        Assert.Equal(0, EntrySearch.Rank("maria", "John", "john@x.com"));
        Assert.Equal(0, EntrySearch.Rank("maria", null, null));
    }

    [Fact]
    public void Ranks_Ordered_3_2_1()
    {
        Assert.Equal(3, EntrySearch.RankExactEmail);
        Assert.Equal(2, EntrySearch.RankName);
        Assert.Equal(1, EntrySearch.RankEmail);
    }

    [Fact]
    public void Order_ExactEmail_ThenName_ThenEmailPartial_ThenRecency()
    {
        var t = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var exactOld = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var nameNew = Guid.Parse("00000000-0000-0000-0000-000000000002");
        var nameOld = Guid.Parse("00000000-0000-0000-0000-000000000003");
        var partialNewest = Guid.Parse("00000000-0000-0000-0000-000000000004");
        var noMatch = Guid.Parse("00000000-0000-0000-0000-000000000005");
        var rows = new (Guid Id, string? Name, string? Email, DateTime At)[]
        {
            (partialNewest, "Zed", "zed.maria@x.com", t.AddHours(-1)),
            (nameOld, "Maria K.", "mk@x.com", t.AddHours(-3)),
            (noMatch, "John", "john@x.com", t),
            (exactOld, "Someone", "MARIA", t.AddHours(-5)),
            (nameNew, "Maria L.", "ml@x.com", t.AddHours(-2)),
        };

        var ordered = rows
            .Select(r => (r.Id, r.At, Rank: EntrySearch.Rank("maria", r.Name, r.Email)))
            .Where(x => x.Rank > 0)
            .OrderByDescending(x => x.Rank).ThenByDescending(x => x.At).ThenByDescending(x => x.Id)
            .Select(x => x.Id)
            .ToList();

        Assert.Equal([exactOld, nameNew, nameOld, partialNewest], ordered);
    }

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("all", true, null)]
    [InlineData("received", true, CollectionEntryStatus.Received)]
    [InlineData("accepted", true, CollectionEntryStatus.Accepted)]
    [InlineData("declined", true, CollectionEntryStatus.Declined)]
    [InlineData("done", true, CollectionEntryStatus.Done)]
    [InlineData("Accepted", false, null)]
    [InlineData("bogus", false, null)]
    public void TryParseStatusFilter_Cases(string? wire, bool ok, byte? expected)
    {
        Assert.Equal(ok, EntrySearch.TryParseStatusFilter(wire, out var status));
        Assert.Equal(expected, status);
    }
}
