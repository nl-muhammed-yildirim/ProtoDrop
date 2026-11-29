using wa.domain;
using wa.domain.Collections;

namespace wa.domain.unit.Collections;

/// <summary>US-027-03: FR-027-3 transition table, EC-027-3 (re-accept after decline, Done terminal).</summary>
public class EntryStatusRulesTests
{
    [Theory]
    [InlineData(CollectionEntryStatus.Received, CollectionEntryStatus.Received, EntryStatusDecision.NoOp)]
    [InlineData(CollectionEntryStatus.Received, CollectionEntryStatus.Accepted, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Received, CollectionEntryStatus.Declined, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Received, CollectionEntryStatus.Done, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Accepted, CollectionEntryStatus.Received, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Accepted, CollectionEntryStatus.Accepted, EntryStatusDecision.NoOp)]
    [InlineData(CollectionEntryStatus.Accepted, CollectionEntryStatus.Declined, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Accepted, CollectionEntryStatus.Done, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Declined, CollectionEntryStatus.Received, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Declined, CollectionEntryStatus.Accepted, EntryStatusDecision.Apply)] // EC-027-3
    [InlineData(CollectionEntryStatus.Declined, CollectionEntryStatus.Declined, EntryStatusDecision.NoOp)]
    [InlineData(CollectionEntryStatus.Declined, CollectionEntryStatus.Done, EntryStatusDecision.Apply)]
    [InlineData(CollectionEntryStatus.Done, CollectionEntryStatus.Received, EntryStatusDecision.Rejected)]
    [InlineData(CollectionEntryStatus.Done, CollectionEntryStatus.Accepted, EntryStatusDecision.Rejected)]
    [InlineData(CollectionEntryStatus.Done, CollectionEntryStatus.Declined, EntryStatusDecision.Rejected)]
    [InlineData(CollectionEntryStatus.Done, CollectionEntryStatus.Done, EntryStatusDecision.NoOp)]
    public void Decide_FullMatrix(byte from, byte to, EntryStatusDecision expected) =>
        Assert.Equal(expected, EntryStatusRules.Decide(from, to));

    [Theory]
    [InlineData("accepted", CollectionEntryStatus.Accepted)]
    [InlineData("declined", CollectionEntryStatus.Declined)]
    [InlineData("done", CollectionEntryStatus.Done)]
    public void TryParseTarget_AcceptsThreeActions(string wire, byte expected)
    {
        Assert.True(EntryStatusRules.TryParseTarget(wire, out var status));
        Assert.Equal(expected, status);
    }

    [Theory]
    [InlineData("received")]
    [InlineData("Done")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("archived")]
    public void TryParseTarget_Rejects(string? wire) => Assert.False(EntryStatusRules.TryParseTarget(wire, out _));

    [Fact]
    public void WireName_AllFour()
    {
        Assert.Equal("received", EntryStatusRules.WireName(CollectionEntryStatus.Received));
        Assert.Equal("accepted", EntryStatusRules.WireName(CollectionEntryStatus.Accepted));
        Assert.Equal("declined", EntryStatusRules.WireName(CollectionEntryStatus.Declined));
        Assert.Equal("done", EntryStatusRules.WireName(CollectionEntryStatus.Done));
    }
}
