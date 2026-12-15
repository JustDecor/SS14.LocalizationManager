using Localization.Database.Entities;
using Localization.Database.Polls;
using Localization.Manager.Voting;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now;

    public ManualClock(DateTimeOffset start) => _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

/// <summary>EfPollStore на SQLite in-memory: JSON-серіалізація, обмеження й повне відновлення. Не перевіряє специфіку PostgreSQL.</summary>
public sealed class PollStoreTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 12, 8, 0, 0, TimeSpan.Zero);

    private static (VoteEngine Engine, PollRegistry Registry) Boot(TestDb db, ManualClock clock)
    {
        var store = new EfPollStore(db.CreateContext);
        var engine = new VoteEngine(clock, store);
        var registry = new PollRegistry(engine);
        registry.RestoreFrom(store);
        return (engine, registry);
    }

    private static CreatePollRequest Request() => new()
    {
        Title = "Який переклад кращий?",
        Description = "опис",
        SubjectKey = "Message:a",
        TemplateName = "standard",
        CreatedBy = "author",
        Options = new[] { new PollOption("o1", "Привіт"), new PollOption("o2", "Вітаю"), new PollOption("o3", "Здоров") },
        Policy = new VotePolicy
        {
            Mode = SelectionMode.MultiChoice,
            MaxChoicesPerVoter = 2,
            Resolution = ResolutionMode.AllAboveThreshold,
            MinVoters = 1,
            ApprovalPercent = 60m,
            DurationHours = 24,
            ShowLiveResults = true,
            EligibleGroups = new[] { "100", "200" },
        },
    };

    private static Voter V(string id) => new(id, new[] { "100" });

    [Fact]
    public void Poll_roundtrips_through_database_after_restart()
    {
        using var db = new TestDb();
        var clock = new ManualClock(Start);
        var (e1, r1) = Boot(db, clock);
        var poll = r1.Create(Request());
        e1.Cast(poll, V("u1"), new[] { "o1", "o2" });
        e1.Cast(poll, V("u2"), new[] { "o1" });
        e1.Cast(poll, V("u2"), new[] { "o3" });
        e1.SetMetadata(poll, "discord.channelId", "111");
        e1.SetMetadata(poll, "discord.channelId", "222"); // повторний запис того самого ключа оновлює значення

        var (e2, r2) = Boot(db, clock);
        var restored = r2.Get(poll.Id)!;

        Assert.Equal(poll.Title, restored.Title);
        Assert.Equal("опис", restored.Description);
        Assert.Equal("Message:a", restored.SubjectKey);
        Assert.Equal("standard", restored.TemplateName);
        Assert.Equal(3, restored.Options.Count);
        Assert.Equal("Вітаю", restored.Options[1].Label);
        Assert.Equal(SelectionMode.MultiChoice, restored.Policy.Mode);
        Assert.Equal(ResolutionMode.AllAboveThreshold, restored.Policy.Resolution);
        Assert.Equal(60m, restored.Policy.ApprovalPercent);
        Assert.Equal(24d, restored.Policy.DurationHours);
        Assert.True(restored.Policy.ShowLiveResults);
        Assert.Equal(new[] { "100", "200" }, restored.Policy.EligibleGroups.ToArray());
        Assert.Equal(poll.OpensAt.UtcDateTime, restored.OpensAt.UtcDateTime);
        Assert.Equal(poll.ClosesAt.UtcDateTime, restored.ClosesAt.UtcDateTime);
        Assert.Equal("222", restored.Metadata["discord.channelId"]);

        Assert.Equal(new long[] { 1, 2, 3 }, restored.BallotHistory.Select(b => b.Sequence).ToArray());
        Assert.Equal(new[] { "o1", "o2" }, restored.BallotHistory[0].OptionIds.ToArray());
        Assert.Equal(new[] { "o3" }, e2.GetSelection(restored, "u2").ToArray());
        Assert.Equal(poll.BallotHistory[2].CastAt.UtcDateTime, restored.BallotHistory[2].CastAt.UtcDateTime);
    }

    [Fact]
    public void Closed_poll_with_override_roundtrips_results_and_status()
    {
        using var db = new TestDb();
        var clock = new ManualClock(Start);
        var (e1, r1) = Boot(db, clock);
        var poll = r1.Create(Request());
        e1.Cast(poll, V("u1"), new[] { "o1" });
        clock.Advance(TimeSpan.FromHours(25));
        Assert.Single(r1.CloseExpired());
        e1.AdminOverride(poll, "admin", new[] { "o3" }, "коментар");

        var (_, r2) = Boot(db, clock);
        var restored = r2.Get(poll.Id)!;

        Assert.Equal(PollStatus.Closed, restored.Status);
        Assert.NotNull(restored.ClosedAt);
        Assert.Equal(2, restored.ResultHistory.Count);
        Assert.Equal(VoteOutcome.Approved, restored.ResultHistory[0].Outcome);
        Assert.Equal(new[] { "o1" }, restored.ResultHistory[0].WinnerOptionIds.ToArray());
        Assert.Equal(1, restored.ResultHistory[0].VoterCount);
        Assert.True(restored.Result!.IsAdminOverride);
        Assert.Equal("admin", restored.Result.OverrideBy);
        Assert.Equal("коментар", restored.Result.OverrideComment);
        Assert.Equal(new[] { "o3" }, restored.Result.WinnerOptionIds.ToArray());
        Assert.Equal(1, restored.BallotHistory.Count);
    }

    [Fact]
    public void Writes_for_unknown_poll_are_rejected()
    {
        using var db = new TestDb();
        var store = new EfPollStore(db.CreateContext);
        var result = new VoteResult(VoteOutcome.NeedsReview, ReviewReason.NoVotes, Array.Empty<string>(), Array.Empty<OptionTally>(), 0, null);

        Assert.Throws<InvalidOperationException>(() => store.ResultAdded(Guid.NewGuid(), result, Start));
        Assert.ThrowsAny<DbUpdateException>(
            () => store.BallotCast(Guid.NewGuid(), new BallotRecord(1, "u", new[] { "o1" }, Start)));
    }

    [Fact]
    public void Duplicate_ballot_sequence_is_rejected_by_unique_index()
    {
        using var db = new TestDb();
        var clock = new ManualClock(Start);
        var (e, r) = Boot(db, clock);
        var poll = r.Create(Request());
        var store = new EfPollStore(db.CreateContext);

        store.BallotCast(poll.Id, new BallotRecord(1, "u1", new[] { "o1" }, Start));

        Assert.ThrowsAny<DbUpdateException>(() => store.BallotCast(poll.Id, new BallotRecord(1, "u2", new[] { "o2" }, Start)));
    }

    [Fact]
    public void Deleting_a_poll_cascades_to_ballots_results_and_metadata()
    {
        using var db = new TestDb();
        var clock = new ManualClock(Start);
        var (e, r) = Boot(db, clock);
        var poll = r.Create(Request());
        e.Cast(poll, V("u1"), new[] { "o1" });
        e.SetMetadata(poll, "k", "v");
        e.Close(poll);

        using (LocalizationDbContext ctx = db.CreateContext())
            ctx.Polls.ExecuteDelete();

        using LocalizationDbContext check = db.CreateContext();
        Assert.Equal(0, check.PollBallots.Count());
        Assert.Equal(0, check.PollResults.Count());
        Assert.Equal(0, check.PollMetadata.Count());
    }
}
