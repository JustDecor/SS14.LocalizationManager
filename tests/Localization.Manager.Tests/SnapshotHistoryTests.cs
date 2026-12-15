using Localization.Manager.Reporting;

namespace Localization.Manager.Tests;

public class SnapshotHistoryTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static ProgressSnapshot Snap(double daysAgo, decimal percent = 10m) =>
        new(Now.AddDays(-daysAgo), 100, 10, 80, 5, 5, percent, null);

    [Fact]
    public void InMemoryStore_AssignsIds_KeepsHistory_AndMarksSent()
    {
        var store = new InMemorySnapshotStore();
        long a = store.Add(Snap(14));
        long b = store.Add(Snap(7));
        store.MarkReportSent(b, Now);

        IReadOnlyList<StoredSnapshot> all = store.GetAll();

        Assert.Equal(2, all.Count);
        Assert.True(a != b);
        Assert.Null(all[0].ReportSentAt);
        Assert.Equal(Now, all[1].ReportSentAt);
        Assert.Throws<InvalidOperationException>(() => store.MarkReportSent(999, Now));
    }

    [Fact]
    public void PickPrevious_TakesNewestAtLeastSixDaysOld()
    {
        var store = new InMemorySnapshotStore();
        store.Add(Snap(30, 1m));
        store.Add(Snap(14, 2m));
        store.Add(Snap(6.5, 3m));
        store.Add(Snap(2, 4m));

        ProgressSnapshot? previous = SnapshotHistory.PickPrevious(store.GetAll(), Now);

        Assert.Equal(3m, previous!.ProgressPercent);
    }

    [Fact]
    public void PickPrevious_NoOldEnoughSnapshot_ReturnsNull()
    {
        var store = new InMemorySnapshotStore();
        store.Add(Snap(2));
        Assert.Null(SnapshotHistory.PickPrevious(store.GetAll(), Now));
        Assert.Null(SnapshotHistory.PickPrevious(Array.Empty<StoredSnapshot>(), Now));
    }

    [Fact]
    public void Unsent_ListsOnlySnapshotsWithoutSentReport_Oldest_First()
    {
        var store = new InMemorySnapshotStore();
        store.Add(Snap(14));
        long second = store.Add(Snap(7));
        store.Add(Snap(0));
        store.MarkReportSent(second, Now);

        IReadOnlyList<StoredSnapshot> unsent = SnapshotHistory.Unsent(store.GetAll());

        Assert.Equal(2, unsent.Count);
        Assert.True(unsent[0].Snapshot.TakenAt < unsent[1].Snapshot.TakenAt);
    }
}
