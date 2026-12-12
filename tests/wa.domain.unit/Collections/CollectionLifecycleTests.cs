using wa.domain;
using wa.domain.Collections;

namespace wa.domain.unit.Collections;

/// <summary>US-025-04 (EC-025-4, FR-028-5): the initial status derives from the due instant and the clock.</summary>
public class CollectionLifecycleTests
{
    private static readonly DateTime Now = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void NoDueDate_Open() => Assert.Equal(CollectionStatus.Open, CollectionLifecycle.InitialStatus(null, Now));

    [Fact]
    public void FutureDue_Open() => Assert.Equal(CollectionStatus.Open, CollectionLifecycle.InitialStatus(Now.AddDays(7), Now));

    [Fact]
    public void DueEqualsNow_PastDue() => Assert.Equal(CollectionStatus.PastDue, CollectionLifecycle.InitialStatus(Now, Now));

    [Fact]
    public void PastDue_PastDue() => Assert.Equal(CollectionStatus.PastDue, CollectionLifecycle.InitialStatus(Now.AddDays(-1), Now));

    [Fact]
    public void FutureDue_OnceNowPassesIt_PastDue()
    {
        var due = Now.AddDays(3);

        Assert.Equal(CollectionStatus.Open, CollectionLifecycle.InitialStatus(due, Now));
        Assert.Equal(CollectionStatus.PastDue, CollectionLifecycle.InitialStatus(due, due.AddTicks(1)));
    }

    // ---- US-028-01 (FR-028-1/5, D-29): the timer predicate, the grace end and the wire names ----

    [Fact]
    public void IsPastDue_OpenDueEqualsNow_True() => Assert.True(CollectionLifecycle.IsPastDue(CollectionStatus.Open, Now, Now));

    [Fact]
    public void IsPastDue_OpenDueOneTickAhead_False() => Assert.False(CollectionLifecycle.IsPastDue(CollectionStatus.Open, Now.AddTicks(1), Now));

    [Fact]
    public void IsPastDue_NoDueDate_False() => Assert.False(CollectionLifecycle.IsPastDue(CollectionStatus.Open, null, Now));

    [Theory]
    [InlineData(CollectionStatus.PastDue)]
    [InlineData(CollectionStatus.Closed)]
    public void IsPastDue_NotOpen_False(byte status) => Assert.False(CollectionLifecycle.IsPastDue(status, Now.AddDays(-1), Now));

    [Fact]
    public void GraceEndsAtUtc_IsDuePlusGraceDays()
    {
        var due = Now.AddDays(-2);

        Assert.Equal(due.AddDays(CollectionLifecycle.DueGraceDays), CollectionLifecycle.GraceEndsAtUtc(due));
    }

    [Fact]
    public void DueGraceDays_IsSeven_D29() => Assert.Equal(7, CollectionLifecycle.DueGraceDays);

    [Theory]
    [InlineData(CollectionStatus.Open, "open")]
    [InlineData(CollectionStatus.PastDue, "pastDue")]
    [InlineData(CollectionStatus.Closed, "closed")]
    public void WireName_MapsStoredByte(byte status, string expected) => Assert.Equal(expected, CollectionStatus.WireName(status));

    // ---- US-028-02 (FR-028-2, AC-028-2, EC-028-4): the late flag is computed from the due date ----

    [Fact]
    public void IsLate_ThreeDaysAfterDue_True() => Assert.True(CollectionLifecycle.IsLate(Now, Now.AddDays(-3)));

    [Fact]
    public void IsLate_ExactlyDue_False() => Assert.False(CollectionLifecycle.IsLate(Now, Now));

    [Fact]
    public void IsLate_OneTickAfterDue_True() => Assert.True(CollectionLifecycle.IsLate(Now.AddTicks(1), Now));

    [Fact]
    public void IsLate_BeforeDue_False() => Assert.False(CollectionLifecycle.IsLate(Now.AddHours(-1), Now));

    [Fact]
    public void IsLate_NoDueDate_False() => Assert.False(CollectionLifecycle.IsLate(Now, null));

    [Fact]
    public void IsLate_FollowsExtendedDueDate()
    {
        var oldDue = Now.AddDays(-3);

        Assert.True(CollectionLifecycle.IsLate(Now, oldDue));
        Assert.False(CollectionLifecycle.IsLate(Now, oldDue.AddDays(10)));
    }

    // ---- US-028-03 (FR-028-3/4, AC-028-3): the close predicate and the re-open rule ----

    [Fact]
    public void IsGraceOver_ExactlyGraceEnd_True() =>
        Assert.True(CollectionLifecycle.IsGraceOver(CollectionStatus.PastDue, Now - CollectionLifecycle.DueGrace, Now));

    [Fact]
    public void IsGraceOver_OneTickBeforeGraceEnd_False() =>
        Assert.False(CollectionLifecycle.IsGraceOver(CollectionStatus.PastDue, Now - CollectionLifecycle.DueGrace + TimeSpan.FromTicks(1), Now));

    [Fact]
    public void IsGraceOver_NoDueDate_False() => Assert.False(CollectionLifecycle.IsGraceOver(CollectionStatus.PastDue, null, Now));

    [Theory]
    [InlineData(CollectionStatus.Open)]
    [InlineData(CollectionStatus.Closed)]
    public void IsGraceOver_NotPastDue_False(byte status) =>
        Assert.False(CollectionLifecycle.IsGraceOver(status, Now.AddDays(-30), Now));

    [Theory]
    [InlineData(CollectionStatus.Open, false)]
    [InlineData(CollectionStatus.PastDue, true)]
    [InlineData(CollectionStatus.Closed, true)]
    public void CanReopen_OnlyWhenNotOpen(byte status, bool expected) => Assert.Equal(expected, CollectionLifecycle.CanReopen(status));

    [Fact]
    public void LatestDueAt_IsMaxValueMinusGrace_LastRepresentableAccepted_OneTickLaterRefused()
    {
        var latest = CollectionLifecycle.LatestDueAtUtc;

        Assert.Equal(DateTime.MaxValue - CollectionLifecycle.DueGrace, latest);
        Assert.True(CollectionLifecycle.IsDueAtRepresentable(latest));
        Assert.Equal(DateTime.MaxValue, CollectionLifecycle.GraceEndsAtUtc(latest)); // does not overflow
        Assert.False(CollectionLifecycle.IsDueAtRepresentable(latest.AddTicks(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => CollectionLifecycle.GraceEndsAtUtc(latest.AddTicks(1)));
    }
}
