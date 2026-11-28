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
}
