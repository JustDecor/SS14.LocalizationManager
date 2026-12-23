using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

/// <summary>Відхилення кандидата, повторне відкриття запису, ручний тег і пропозиція в відкритому голосуванні.</summary>
public class CandidateReviewTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeTagStore : IEntryTagStore
    {
        public HashSet<string> ManualReview { get; } = new(StringComparer.Ordinal);

        public bool SetManualReview(string entryKey, bool enabled, string changedBy, DateTimeOffset now)
        {
            if (enabled)
            {
                ManualReview.Add(entryKey);
            }
            else
            {
                ManualReview.Remove(entryKey);
            }

            return true;
        }
    }

    private readonly InMemoryDecisionStore _decisions = new();
    private readonly InMemoryProposalStore _proposals = new();
    private readonly InMemoryCandidateRejectionStore _rejections = new();
    private readonly FakeTagStore _tags = new();
    private readonly InMemoryAuditLog _audit = new();
    private readonly VoteEngine _engine = new();
    private readonly PollRegistry _registry;
    private readonly TranslationWorkflow _flow;
    private readonly EntryCommandService _svc;

    public CandidateReviewTests()
    {
        _registry = new PollRegistry(_engine);
        _flow = new TranslationWorkflow(_engine, _registry, _decisions);
        var catalog = new InMemoryEntryCatalog(new[]
        {
            Details("Message:two", Cand("repo:1", "Привіт"), Cand("repo:2", "Вітаю"), Cand("user:p1", "Здоров", CandidateOrigin.User)),
            Details("Message:done", approved: new ApprovedTranslation("repo:1", "Готово", true), Cand("repo:1", "Готово")),
        });
        _svc = new EntryCommandService(
            catalog, _flow, _decisions, new FixedTime(T0),
            rejections: _rejections, proposals: _proposals, tags: _tags, audit: _audit);
    }

    private static CandidateInfo Cand(string id, string text, CandidateOrigin origin = CandidateOrigin.Repository) =>
        new(id, text, origin, origin == CandidateOrigin.User ? "111" : "src", CandidateStatus.Active, true, T0);

    private static EntryDetails Details(string key, params CandidateInfo[] cands) => Details(key, null, cands);

    private static EntryDetails Details(string key, ApprovedTranslation? approved, params CandidateInfo[] cands) =>
        new(new EntryInfo(key, Array.Empty<string>(), 5, approved, cands, false, false, false, null, T0), "English", "H1", "f.ftl", 1);

    [Fact]
    public void Reject_RequiresAdmin_AndExistingActiveCandidate()
    {
        Assert.Equal(AdminActionResult.NotAllowed, _svc.AdminReject("Message:two", "repo:2", "42", isAdmin: false).Result);
        Assert.Equal(AdminActionResult.EntryNotFound, _svc.AdminReject("Message:missing", "repo:2", "42", true).Result);
        Assert.Equal(AdminActionResult.CandidateNotFound, _svc.AdminReject("Message:two", "repo:zzz", "42", true).Result);

        AdminActionOutcome done = _svc.AdminReject("Message:two", "repo:2", "42", true, "дублікат");
        Assert.True(done.Success);
        Assert.Equal(new[] { "repo:2" }, _rejections.GetRejected(new[] { "Message:two" })["Message:two"]);
        Assert.Equal("reject", _audit.Recent(1)[0].Action);
    }

    [Fact]
    public void Reject_UserProposal_SetsProposalStatusRejected()
    {
        _proposals.Add(new TranslationProposal("p1", "Message:two", "Здоров", "H1", "111", ProposalStatus.Active, T0, Array.Empty<string>()));

        Assert.True(_svc.AdminReject("Message:two", "user:p1", "42", true).Success);

        Assert.Equal(ProposalStatus.Rejected, _proposals.GetForEntry("Message:two").Single().Status);
        Assert.Empty(_proposals.GetActiveForEntries(new[] { "Message:two" }));
    }

    [Fact]
    public void Reopen_RevokesApproval_ClearsRejectionsAndTag_AndIsAudited()
    {
        _rejections.Reject("Message:done", "repo:1", "42", null, T0);
        Assert.True(_svc.AdminReview("Message:done", true, "42", true).Success);
        Assert.Contains("Message:done", _tags.ManualReview);

        AdminActionOutcome outcome = _svc.AdminReopen("Message:done", "42", true, "переробити");

        Assert.True(outcome.Success);
        Assert.Equal(DecisionReason.Applied, outcome.Reason);
        Assert.Equal(DecisionKind.Revoke, _decisions.GetCurrent("Message:done")!.Kind);
        Assert.Empty(_rejections.GetRejected(new[] { "Message:done" }));
        Assert.DoesNotContain("Message:done", _tags.ManualReview);
        Assert.Null(_flow.BuildOverlay("Message:done").Approval);
        Assert.Equal("reopen", _audit.Recent(1)[0].Action);
        Assert.Equal(AdminActionResult.EntryNotFound, _svc.AdminReopen("Message:missing", "42", true).Result);
        Assert.Equal(AdminActionResult.NotAllowed, _svc.AdminReopen("Message:done", "42", false).Result);
    }

    [Fact]
    public void Review_TogglesManualReviewTag_DeniesNonAdmin()
    {
        Assert.Equal(AdminActionResult.NotAllowed, _svc.AdminReview("Message:two", true, "42", false).Result);
        Assert.Equal(AdminActionResult.EntryNotFound, _svc.AdminReview("Message:missing", true, "42", true).Result);

        Assert.True(_svc.AdminReview("Message:two", true, "42", true).Success);
        Assert.Contains("Message:two", _tags.ManualReview);

        Assert.True(_svc.AdminReview("Message:two", false, "43", true).Success);
        Assert.DoesNotContain("Message:two", _tags.ManualReview);
    }

    [Fact]
    public void Review_WithoutTagStore_IsNotAvailable()
    {
        var svc = new EntryCommandService(
            new InMemoryEntryCatalog(Array.Empty<EntryDetails>()), _flow, _decisions, new FixedTime(T0));

        Assert.Equal(AdminActionResult.NotAvailable, svc.AdminReview("Message:two", true, "42", true).Result);
        Assert.Equal(AdminActionResult.NotAvailable, svc.AdminReject("Message:two", "repo:1", "42", true).Result);
    }

    [Fact]
    public void AddProposalToVoting_AddsOption_ToOpenPoll()
    {
        var proposal = new TranslationProposal("p9", "Message:two", "Новий варіант", "H1", "111", ProposalStatus.Active, T0, Array.Empty<string>());
        Assert.Equal(PollOptionAddResult.NoOpenPoll, _svc.AddProposalToVoting("Message:two", proposal));

        StartVotingOutcome started = _svc.StartVoting("Message:two", "admin", new VotePolicy());
        Poll poll = started.Poll!;
        Assert.Equal(3, poll.Options.Count);

        Assert.Equal(PollOptionAddResult.Added, _svc.AddProposalToVoting("Message:two", proposal));
        Assert.Equal(4, poll.Options.Count);
        Assert.Equal("user:p9", poll.Options[^1].Id);
        Assert.Equal("Новий варіант", poll.Options[^1].Label);

        Assert.Equal(PollOptionAddResult.AlreadyAdded, _svc.AddProposalToVoting("Message:two", proposal));

        _engine.Close(poll);
        var other = new TranslationProposal("p10", "Message:two", "Ще один", "H1", "112", ProposalStatus.Active, T0, Array.Empty<string>());
        Assert.Equal(PollOptionAddResult.NoOpenPoll, _svc.AddProposalToVoting("Message:two", other));
    }

    [Fact]
    public void VoteEngine_AddOption_ValidatesAndPersists()
    {
        var store = new InMemoryPollStore();
        var engine = new VoteEngine(store: store);
        var registry = new PollRegistry(engine);
        Poll poll = registry.Create(new CreatePollRequest
        {
            Title = "T",
            CreatedBy = "admin",
            Options = new[] { new PollOption("o1", "A"), new PollOption("o2", "B") },
            Policy = new VotePolicy(),
        });

        Assert.Equal(AddOptionStatus.InvalidOption, engine.AddOption(poll, new PollOption("o3", " ")));
        Assert.Equal(AddOptionStatus.Added, engine.AddOption(poll, new PollOption("o3", "C")));
        Assert.Equal(AddOptionStatus.DuplicateOption, engine.AddOption(poll, new PollOption("o3", "C")));

        engine.Close(poll);
        Assert.Equal(AddOptionStatus.PollClosed, engine.AddOption(poll, new PollOption("o4", "D")));

        PollSnapshot snapshot = store.LoadAll().Single();
        Assert.Equal(3, snapshot.Options.Count);
    }
}
