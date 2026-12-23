using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

/// <summary>Збереження й відновлення голосувань: «перезапуск» = новий VoteEngine/PollRegistry над тим самим сховищем.</summary>
public sealed class PersistenceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    private sealed class FailingStore : IPollStore
    {
        public InMemoryPollStore Inner { get; } = new();
        public bool FailBallots { get; set; }
        public bool FailResults { get; set; }

        public void PollCreated(PollSnapshot snapshot) => Inner.PollCreated(snapshot);

        public void BallotCast(Guid pollId, BallotRecord ballot)
        {
            if (FailBallots)
                throw new IOException("база недоступна");
            Inner.BallotCast(pollId, ballot);
        }

        public void ResultAdded(Guid pollId, VoteResult result, DateTimeOffset? closedAt)
        {
            if (FailResults)
                throw new IOException("база недоступна");
            Inner.ResultAdded(pollId, result, closedAt);
        }

        public void MetadataSet(Guid pollId, string key, string value) => Inner.MetadataSet(pollId, key, value);

        public void OptionsUpdated(Guid pollId, IReadOnlyList<PollOption> options) => Inner.OptionsUpdated(pollId, options);

        public IReadOnlyList<PollSnapshot> LoadAll() => Inner.LoadAll();
    }

    private static (VoteEngine Engine, PollRegistry Registry) Boot(ManualTimeProvider time, IPollStore store, int maxActive = 0)
    {
        var engine = new VoteEngine(time, store);
        var registry = new PollRegistry(engine, maxActive);
        registry.RestoreFrom(store);
        return (engine, registry);
    }

    private static CreatePollRequest Request(string? subject = null) => new()
    {
        Title = "Test",
        CreatedBy = "author",
        Options = new[] { new PollOption("o1", "A"), new PollOption("o2", "B") },
        Policy = new VotePolicy { MinVoters = 1, ApprovalPercent = 50, EligibleGroups = new[] { "g1" } },
        SubjectKey = subject,
    };

    private static Voter V(string id) => new(id, new[] { "g1" });

    [Fact]
    public void Open_poll_survives_restart_with_ballots_changes_and_metadata()
    {
        var time = new ManualTimeProvider(Start);
        var store = new InMemoryPollStore();
        var (e1, r1) = Boot(time, store);
        var poll = r1.Create(Request("k1"));

        Assert.True(e1.Cast(poll, V("u1"), new[] { "o1" }).Success);
        Assert.True(e1.Cast(poll, V("u2"), new[] { "o2" }).Success);
        Assert.Equal(CastStatus.Changed, e1.Cast(poll, V("u2"), new[] { "o1" }).Status);
        e1.SetMetadata(poll, "discord.messageId", "42");

        var (e2, r2) = Boot(time, store);
        var restored = r2.Get(poll.Id);

        Assert.NotNull(restored);
        Assert.NotSame(poll, restored);
        Assert.Equal(PollStatus.Open, restored!.Status);
        Assert.Equal(new long[] { 1, 2, 3 }, restored.BallotHistory.Select(b => b.Sequence).ToArray());
        Assert.Equal(new[] { "o1" }, e2.GetSelection(restored, "u2").ToArray());
        Assert.Equal("42", restored.Metadata["discord.messageId"]);
        Assert.Equal(new[] { "g1" }, restored.Policy.EligibleGroups.ToArray());
        Assert.Equal(poll.ClosesAt, restored.ClosesAt);
        Assert.Equal(2, e2.Evaluate(restored).Tallies.Single(t => t.OptionId == "o1").Votes);
        Assert.Same(restored, r2.FindByShortId(poll.ShortId));

        // Після перезапуску голосування продовжується: новий голос зберігається й переживає ще один перезапуск.
        Assert.Equal(CastStatus.Accepted, e2.Cast(restored, V("u3"), new[] { "o2" }).Status);
        var (_, r3) = Boot(time, store);
        Assert.Equal(4, r3.Get(poll.Id)!.BallotHistory.Count);
    }

    [Fact]
    public void Restored_open_poll_still_blocks_duplicate_subject_and_counts_toward_limit()
    {
        var time = new ManualTimeProvider(Start);
        var store = new InMemoryPollStore();
        var (_, r1) = Boot(time, store, maxActive: 1);
        r1.Create(Request("k1"));

        var (_, r2) = Boot(time, store, maxActive: 1);

        Assert.Throws<PollConflictException>(() => r2.Create(Request("k1")));
        Assert.Throws<PollConflictException>(() => r2.Create(Request("other")));
    }

    [Fact]
    public void Poll_that_expired_while_bot_was_offline_is_closed_after_restart()
    {
        var time = new ManualTimeProvider(Start);
        var store = new InMemoryPollStore();
        var (e1, r1) = Boot(time, store);
        var poll = r1.Create(Request());
        e1.Cast(poll, V("u1"), new[] { "o1" });

        time.Advance(TimeSpan.FromHours(49)); // бот був вимкнений
        var (_, r2) = Boot(time, store);
        var closed = r2.CloseExpired();

        var (p, result) = Assert.Single(closed);
        Assert.Equal(poll.Id, p.Id);
        Assert.Equal(VoteOutcome.Approved, result.Outcome);
        Assert.Equal(new[] { "o1" }, result.WinnerOptionIds.ToArray());

        var (_, r3) = Boot(time, store);
        Assert.Equal(PollStatus.Closed, r3.Get(poll.Id)!.Status);
        Assert.Empty(r3.CloseExpired());
    }

    [Fact]
    public void Closed_poll_keeps_result_and_admin_override_history_after_restart()
    {
        var time = new ManualTimeProvider(Start);
        var store = new InMemoryPollStore();
        var (e1, r1) = Boot(time, store);
        var poll = r1.Create(Request());
        e1.Cast(poll, V("u1"), new[] { "o1" });
        e1.Close(poll);
        e1.AdminOverride(poll, "admin", new[] { "o2" }, "вручну");

        var (e2, r2) = Boot(time, store);
        var restored = r2.Get(poll.Id)!;

        Assert.Equal(PollStatus.Closed, restored.Status);
        Assert.NotNull(restored.ClosedAt);
        Assert.Equal(2, restored.ResultHistory.Count);
        Assert.False(restored.ResultHistory[0].IsAdminOverride);
        Assert.True(restored.Result!.IsAdminOverride);
        Assert.Equal("admin", restored.Result.OverrideBy);
        Assert.Equal(new[] { "o2" }, restored.Result.WinnerOptionIds.ToArray());
        Assert.Equal(1, restored.BallotHistory.Count); // голоси не стерті

        // Повторне закриття нічого не додає.
        e2.Close(restored);
        Assert.Equal(2, restored.ResultHistory.Count);
        Assert.Equal(CastStatus.PollClosed, e2.Cast(restored, V("u9"), new[] { "o1" }).Status);
    }

    [Fact]
    public void Failed_ballot_write_means_the_vote_is_not_accepted()
    {
        var time = new ManualTimeProvider(Start);
        var store = new FailingStore();
        var (e, r) = Boot(time, store);
        var poll = r.Create(Request());

        store.FailBallots = true;
        Assert.Throws<IOException>(() => e.Cast(poll, V("u1"), new[] { "o1" }));
        Assert.Empty(poll.BallotHistory);
        Assert.Empty(e.GetSelection(poll, "u1"));

        store.FailBallots = false;
        Assert.Equal(CastStatus.Accepted, e.Cast(poll, V("u1"), new[] { "o1" }).Status);
        Assert.Equal(1, poll.BallotHistory.Single().Sequence);
    }

    [Fact]
    public void Failed_result_write_leaves_the_poll_open()
    {
        var time = new ManualTimeProvider(Start);
        var store = new FailingStore();
        var (e, r) = Boot(time, store);
        var poll = r.Create(Request());
        e.Cast(poll, V("u1"), new[] { "o1" });

        store.FailResults = true;
        Assert.Throws<IOException>(() => e.Close(poll));
        Assert.Equal(PollStatus.Open, poll.Status);
        Assert.Empty(poll.ResultHistory);

        store.FailResults = false;
        e.Close(poll);
        Assert.Equal(PollStatus.Closed, poll.Status);
    }

    [Fact]
    public void RestoreFrom_is_idempotent_and_ClosedPollsWithout_finds_unannounced()
    {
        var time = new ManualTimeProvider(Start);
        var store = new InMemoryPollStore();
        var (e1, r1) = Boot(time, store);
        var announced = r1.Create(Request("a"));
        var unannounced = r1.Create(Request("b"));
        var open = r1.Create(Request("c"));
        e1.Close(announced);
        e1.Close(unannounced);
        e1.SetMetadata(announced, "discord.announced", "yes");

        var (_, r2) = Boot(time, store);
        Assert.Equal(0, r2.RestoreFrom(store));

        Assert.Equal(unannounced.Id, Assert.Single(r2.ClosedPollsWithout("discord.announced")).Id);
        Assert.Equal(open.Id, Assert.Single(r2.OpenPolls()).Id);
    }

    [Fact]
    public void Engine_without_store_behaves_as_before()
    {
        var time = new ManualTimeProvider(Start);
        var engine = new VoteEngine(time);
        var registry = new PollRegistry(engine);
        var poll = registry.Create(Request());

        engine.SetMetadata(poll, "k", "v");

        Assert.Equal("v", poll.Metadata["k"]);
        Assert.Equal(CastStatus.Accepted, engine.Cast(poll, V("u1"), new[] { "o1" }).Status);
    }
}
