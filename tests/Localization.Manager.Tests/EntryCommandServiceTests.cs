using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

public class EntryCommandServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private readonly InMemoryDecisionStore _decisions = new();
    private readonly EntryCommandService _svc;

    public EntryCommandServiceTests()
    {
        var engine = new VoteEngine();
        var flow = new TranslationWorkflow(engine, new PollRegistry(engine), _decisions);
        var catalog = new InMemoryEntryCatalog(new[]
        {
            Details("Message:hello", 5, Cand("a", "Привіт"), Cand("b", "привіт", CandidateOrigin.Imported), Cand("c", "Вітаю")),
            Details("Message:none", 20),
            Details("Message:done", 8, approved: new ApprovedTranslation("x", "Готово", true)),
        });
        _svc = new EntryCommandService(catalog, flow, _decisions, new FixedTime(T0));
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private static CandidateInfo Cand(string id, string text, CandidateOrigin origin = CandidateOrigin.Repository) =>
        new(id, text, origin, "src", CandidateStatus.Active, true, T0);

    private static EntryDetails Details(string key, int len, params CandidateInfo[] cands) => Details(key, len, null, cands);

    private static EntryDetails Details(string key, int len, ApprovedTranslation? approved, params CandidateInfo[] cands) =>
        new(new EntryInfo(key, new[] { "Chat" }, len, approved, cands, false, false, false, null, T0),
            "English text", "H1", "Resources/Locale/en-US/a.ftl", 3);

    [Fact]
    public void Describe_UnknownOrBlank_ReturnsNull()
    {
        Assert.Null(_svc.Describe("Message:missing"));
        Assert.Null(_svc.Describe("  "));
    }

    [Fact]
    public void Describe_MergesEqualTextsAndCountsSupporters()
    {
        EntryView view = _svc.Describe(" Message:hello ")!;

        Assert.Equal(EntryState.CandidatesAvailable, view.State);
        Assert.Equal(2, view.Candidates.Count);
        Assert.Equal("Привіт", view.Candidates[0].Text);
        Assert.Equal(2, view.Candidates[0].Supporters);
        Assert.Equal("English text", view.SourceText);
        Assert.Equal(3, view.Line);
    }

    [Fact]
    public void Describe_ApprovedEntry_HasNoCandidateGroups()
    {
        EntryView view = _svc.Describe("Message:done")!;

        Assert.Equal(EntryState.Approved, view.State);
        Assert.Equal("Готово", view.Approved!.Text);
        Assert.Empty(view.Candidates);
    }

    [Fact]
    public void GetQueue_OrdersByPriority_AndClampsLimit()
    {
        IReadOnlyList<QueueItem> queue = _svc.GetQueue(1000, new TranslationQueueOptions { PreferVariants = false });

        // Затверджений, але ще жодного разу не показаний запис іде останнім (NotYetShown).
        Assert.Equal(new[] { "Message:none", "Message:hello", "Message:done" }, queue.Select(i => i.Entry.EntryKey).ToArray());
        Assert.Equal(QueuePriority.NoCandidates, queue[0].Priority);
        Assert.Equal(QueuePriority.NotYetShown, queue[2].Priority);
        Assert.Single(_svc.GetQueue(0)); // нижня межа 1
    }

    [Fact]
    public void GetStatus_CountsEntries()
    {
        var status = _svc.GetStatus("abc");

        Assert.Equal(3, status.Total);
        Assert.Equal(1, status.Approved);
        Assert.Equal("abc", status.CommitHash);
    }

    [Fact]
    public void AdminApprove_RequiresAdmin()
    {
        AdminActionOutcome result = _svc.AdminApprove("Message:hello", "a", "42", isAdmin: false);

        Assert.Equal(AdminActionResult.NotAllowed, result.Result);
        Assert.Null(_decisions.GetCurrent("Message:hello"));
    }

    [Fact]
    public void AdminApprove_SavesDecisionWithHash_AndKeepsHistory()
    {
        Assert.True(_svc.AdminApprove("Message:hello", "a", "42", true, "ок").Success);
        Assert.True(_svc.AdminApprove("Message:hello", "c", "42", true).Success);

        TranslationDecision current = _decisions.GetCurrent("Message:hello")!;
        Assert.Equal("Вітаю", current.Text);
        Assert.Equal("H1", current.SourceHash);
        Assert.Equal(DecisionKind.Admin, current.Kind);
        Assert.Equal(2, _svc.Describe("Message:hello")!.History.Count);
    }

    [Fact]
    public void AdminApprove_UnknownEntryOrCandidate_AreReported()
    {
        Assert.Equal(AdminActionResult.EntryNotFound, _svc.AdminApprove("Message:missing", "a", "42", true).Result);

        AdminActionOutcome bad = _svc.AdminApprove("Message:hello", "zzz", "42", true);
        Assert.Equal(AdminActionResult.CandidateNotFound, bad.Result);
        Assert.Equal(DecisionReason.UnknownCandidate, bad.Reason);
    }

    [Fact]
    public void Explain_CoversEveryReason()
    {
        foreach (DecisionReason reason in Enum.GetValues<DecisionReason>())
        {
            Assert.False(EntryCommandService.Explain(reason).StartsWith("Невідома"));
        }
    }
}
