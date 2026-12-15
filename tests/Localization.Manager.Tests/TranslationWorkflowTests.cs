using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

public class TranslationWorkflowTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly VoteEngine _engine = new();
    private readonly InMemoryDecisionStore _store = new();
    private readonly PollRegistry _registry;
    private readonly TranslationWorkflow _flow;

    public TranslationWorkflowTests()
    {
        _registry = new PollRegistry(_engine);
        _flow = new TranslationWorkflow(_engine, _registry, _store);
    }

    private static CandidateInfo Cand(string id, string text, CandidateOrigin origin = CandidateOrigin.Repository,
        CandidateStatus status = CandidateStatus.Active) => new(id, text, origin, "src", status, true, T0);

    private static EntryInfo Entry(params CandidateInfo[] candidates) =>
        new("Message:hello", Array.Empty<string>(), 5, null, candidates, false, false, false, null, T0);

    private static readonly VotePolicy Policy = new() { MinVoters = 2, ApprovalPercent = 60m };

    private Poll VoteFor(Poll poll, string optionId, params string[] voters)
    {
        foreach (string v in voters)
        {
            Assert.True(_engine.Cast(poll, new Voter(v), new[] { optionId }).Success);
        }

        return poll;
    }

    [Fact]
    public void StartVoting_CreatesOptionPerDistinctText_WithMetadata()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("b", "привіт"), Cand("c", "Вітаю"));

        Poll poll = _flow.StartVoting(entry, "H1", "admin", Policy);

        Assert.Equal(2, poll.Options.Count);
        Assert.Equal("Message:hello", poll.SubjectKey);
        Assert.Equal("H1", poll.Metadata[TranslationWorkflow.MetaSourceHash]);
        Assert.True(_flow.BuildOverlay("Message:hello").HasActiveVoting);
    }

    [Fact]
    public void StartVoting_SingleVariant_Throws() =>
        Assert.Throws<InvalidOperationException>(() => _flow.StartVoting(Entry(Cand("a", "Привіт")), "H1", "admin", Policy));

    [Fact]
    public void StartVoting_AlreadyApproved_Throws()
    {
        EntryInfo approved = Entry(Cand("a", "Привіт"), Cand("b", "Вітаю")) with { Approved = new ApprovedTranslation("a", "Привіт", true) };
        Assert.Throws<InvalidOperationException>(() => _flow.StartVoting(approved, "H1", "admin", Policy));
    }

    [Fact]
    public void ApplyPollResult_WinningVote_CreatesDecision_AndIsIdempotent()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("b", "Вітаю"));
        Poll poll = VoteFor(_flow.StartVoting(entry, "H1", "admin", Policy), "a", "u1", "u2");
        VoteResult result = _engine.Close(poll);

        DecisionOutcome first = _flow.ApplyPollResult(poll, result, entry, "H1");
        DecisionOutcome second = _flow.ApplyPollResult(poll, result, entry, "H1");

        Assert.Equal(DecisionReason.Applied, first.Reason);
        Assert.Equal("a", first.Decision!.CandidateId);
        Assert.Equal(DecisionKind.Vote, first.Decision.Kind);
        Assert.Equal(DecisionReason.AlreadyApplied, second.Reason);
        Assert.Equal(1, _store.GetHistory("Message:hello").Count);
    }

    [Fact]
    public void ApplyPollResult_NoVotes_NeedsReview_NoDecision()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("b", "Вітаю"));
        Poll poll = _flow.StartVoting(entry, "H1", "admin", Policy);

        DecisionOutcome outcome = _flow.ApplyPollResult(poll, _engine.Close(poll), entry, "H1");

        Assert.Equal(DecisionReason.NeedsReview, outcome.Reason);
        Assert.Null(_store.GetCurrent("Message:hello"));
    }

    [Fact]
    public void ApplyPollResult_SourceChangedDuringVote_IsRejected()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("b", "Вітаю"));
        Poll poll = VoteFor(_flow.StartVoting(entry, "H1", "admin", Policy), "a", "u1", "u2");

        DecisionOutcome outcome = _flow.ApplyPollResult(poll, _engine.Close(poll), entry, "H2");

        Assert.Equal(DecisionReason.SourceChanged, outcome.Reason);
        Assert.Null(_store.GetCurrent("Message:hello"));
    }

    [Fact]
    public void ApplyPollResult_AdminOverride_ReplacesVoteDecision_KeepingHistory()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("b", "Вітаю"));
        Poll poll = VoteFor(_flow.StartVoting(entry, "H1", "admin", Policy), "a", "u1", "u2");
        _flow.ApplyPollResult(poll, _engine.Close(poll), entry, "H1");

        VoteResult overridden = _engine.AdminOverride(poll, "boss", new[] { "b" }, "краще звучить");
        DecisionOutcome outcome = _flow.ApplyPollResult(poll, overridden, entry, "H1");

        Assert.Equal(DecisionReason.Applied, outcome.Reason);
        TranslationDecision current = _store.GetCurrent("Message:hello")!;
        Assert.Equal("b", current.CandidateId);
        Assert.Equal(DecisionKind.Admin, current.Kind);
        Assert.Equal("boss", current.DecidedBy);
        Assert.Equal(2, _store.GetHistory("Message:hello").Count);
    }

    [Fact]
    public void ApplyPollResult_WrongEntry_IsRejected()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("b", "Вітаю"));
        Poll poll = VoteFor(_flow.StartVoting(entry, "H1", "admin", Policy), "a", "u1", "u2");
        EntryInfo other = entry with { EntryKey = "Message:other" };

        Assert.Equal(DecisionReason.WrongEntry, _flow.ApplyPollResult(poll, _engine.Close(poll), other, "H1").Reason);
    }

    [Fact]
    public void ApproveByAdmin_UnknownOrRejectedCandidate_IsRefused_ValidOneIsStored()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"), Cand("r", "Погано", status: CandidateStatus.Rejected));

        Assert.Equal(DecisionReason.UnknownCandidate, _flow.ApproveByAdmin(entry, "r", "H1", "boss", null).Reason);
        Assert.Equal(DecisionReason.UnknownCandidate, _flow.ApproveByAdmin(entry, "zzz", "H1", "boss", null).Reason);
        Assert.Equal(DecisionReason.Applied, _flow.ApproveByAdmin(entry, "a", "H1", "boss", "ок").Reason);
        Assert.Equal("Привіт", _store.GetCurrent("Message:hello")!.Text);
    }

    [Fact]
    public void BuildOverlay_ReflectsApproval_AndOutdatesWhenHashChanges()
    {
        EntryInfo entry = Entry(Cand("a", "Привіт"));
        _flow.ApproveByAdmin(entry, "a", "H1", "boss", null);

        EntryOverlay overlay = _flow.BuildOverlay("Message:hello");

        Assert.Equal("H1", overlay.Approval!.SourceHashAtApproval);
        Assert.False(overlay.HasActiveVoting);
        Assert.Equal(_store.GetCurrent("Message:hello")!.DecidedAt, overlay.StateChangedAt);
    }
}
