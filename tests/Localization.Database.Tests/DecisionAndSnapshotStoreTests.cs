using Localization.Database.Translation;
using Localization.Manager.Reporting;
using Localization.Manager.Translation;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

/// <summary>EfDecisionStore / EfSnapshotStore на SQLite in-memory (не перевіряє специфіку PostgreSQL).</summary>
public sealed class DecisionAndSnapshotStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static TranslationDecision Decision(string id, string candidate, DecisionKind kind = DecisionKind.Vote, Guid? poll = null) =>
        new(id, "Message:hello", candidate, "Привіт", "H1", kind, T0, kind == DecisionKind.Admin ? "boss" : null, "ок", poll);

    [Fact]
    public void Decisions_RoundTrip_CurrentIsLatest_HistoryKeepsAll()
    {
        using var db = new TestDb();
        var store = new EfDecisionStore(db.CreateContext);
        var poll = Guid.NewGuid();

        Assert.Null(store.GetCurrent("Message:hello"));
        store.Add(Decision("d1", "a", poll: poll));
        store.Add(Decision("d2", "b", DecisionKind.Admin));

        TranslationDecision current = store.GetCurrent("Message:hello")!;
        IReadOnlyList<TranslationDecision> history = store.GetHistory("Message:hello");

        Assert.Equal("b", current.CandidateId);
        Assert.Equal(DecisionKind.Admin, current.Kind);
        Assert.Equal("boss", current.DecidedBy);
        Assert.Equal(new[] { "d1", "d2" }, history.Select(h => h.Id).ToArray());
        Assert.Equal(poll, history[0].PollId);
        Assert.Equal(T0, history[0].DecidedAt);
        Assert.Empty(store.GetHistory("Message:other"));
    }

    [Fact]
    public void Decisions_DuplicateDecisionId_IsRejected()
    {
        using var db = new TestDb();
        var store = new EfDecisionStore(db.CreateContext);
        store.Add(Decision("d1", "a"));
        Assert.Throws<DbUpdateException>(() => store.Add(Decision("d1", "b")));
    }

    [Fact]
    public void Workflow_WorksOnTopOfEfDecisionStore()
    {
        using var db = new TestDb();
        var store = new EfDecisionStore(db.CreateContext);
        var engine = new Localization.Manager.Voting.VoteEngine();
        var flow = new TranslationWorkflow(engine, new Localization.Manager.Voting.PollRegistry(engine), store);
        var entry = new EntryInfo("Message:hello", Array.Empty<string>(), 5, null,
            new[] { new CandidateInfo("a", "Привіт", CandidateOrigin.Repository, "s", CandidateStatus.Active, true, T0) },
            false, false, false, null, T0);

        Assert.True(flow.ApproveByAdmin(entry, "a", "H1", "boss", null).Success);

        Assert.Equal("H1", flow.BuildOverlay("Message:hello").Approval!.SourceHashAtApproval);
    }

    [Fact]
    public void Snapshots_RoundTrip_AndReportSentMarker()
    {
        using var db = new TestDb();
        var store = new EfSnapshotStore(db.CreateContext);
        var snap = new ProgressSnapshot(T0, 10000, 6740, 2000, 1222, 38, 67.4m, "abc1234");

        long id = store.Add(snap);
        store.Add(snap with { TakenAt = T0.AddDays(7), ProgressPercent = 69.0m });
        store.MarkReportSent(id, T0.AddHours(1));

        IReadOnlyList<StoredSnapshot> all = store.GetAll();

        Assert.Equal(2, all.Count);
        Assert.Equal(snap, all[0].Snapshot);
        Assert.Equal(T0.AddHours(1), all[0].ReportSentAt);
        Assert.Null(all[1].ReportSentAt);
        Assert.Equal(1, SnapshotHistory.Unsent(all).Count);
        Assert.Throws<InvalidOperationException>(() => store.MarkReportSent(999, T0));
    }
}
