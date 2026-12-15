using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.Manager.Tests;

public class ProposalServiceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeValidator : IProposalValidator
    {
        public ProposalValidation Result { get; set; } = ProposalValidation.Ok;
        public int Calls { get; private set; }

        public ProposalValidation Validate(EntryDetails entry, string text)
        {
            Calls++;
            return Result;
        }
    }

    private readonly InMemoryProposalStore _proposals = new();
    private readonly InMemoryDecisionStore _decisions = new();
    private readonly FakeValidator _validator = new();
    private readonly VoteEngine _engine = new();
    private readonly PollRegistry _registry;
    private readonly TranslationWorkflow _flow;
    private readonly InMemoryEntryCatalog _catalog;
    private readonly ProposalService _svc;
    private readonly EntryCommandService _commands;

    public ProposalServiceTests()
    {
        _registry = new PollRegistry(_engine);
        _flow = new TranslationWorkflow(_engine, _registry, _decisions);
        _catalog = new InMemoryEntryCatalog(new[]
        {
            Details("Message:none"),
            Details("Message:one", Cand("a", "Привіт")),
            Details("Message:two", Cand("a", "Привіт"), Cand("b", "Вітаю")),
            Details("Message:done", approved: new ApprovedTranslation("x", "Готово", true)),
        });
        _svc = new ProposalService(_catalog, _proposals, _validator, new FixedTime(T0));
        _commands = new EntryCommandService(_catalog, _flow, _decisions, new FixedTime(T0));
    }

    private static CandidateInfo Cand(string id, string text) =>
        new(id, text, CandidateOrigin.Repository, "src", CandidateStatus.Active, true, T0);

    private static EntryDetails Details(string key, params CandidateInfo[] cands) => Details(key, null, cands);

    private static EntryDetails Details(string key, ApprovedTranslation? approved, params CandidateInfo[] cands) =>
        new(new EntryInfo(key, Array.Empty<string>(), 5, approved, cands, false, false, false, null, T0), "English", "H1", "f.ftl", 1);

    [Fact]
    public void Submit_Valid_StoresActiveProposalWithSourceHash()
    {
        ProposalOutcome outcome = _svc.Submit("Message:none", "  Привіт\r\nсвіте  ", "111");

        Assert.True(outcome.Success);
        Assert.Equal("Привіт\nсвіте", outcome.Proposal!.Text);
        Assert.Equal("H1", outcome.Proposal.SourceHash);
        Assert.Equal(1, _proposals.GetForEntry("Message:none").Count);
    }

    [Fact]
    public void Submit_UnknownEmptyAndTooLong_AreRejectedWithoutValidatorCall()
    {
        Assert.Equal(ProposalResult.EntryNotFound, _svc.Submit("Message:missing", "x", "1").Result);
        Assert.Equal(ProposalResult.EmptyText, _svc.Submit("Message:none", " \n ", "1").Result);
        Assert.Equal(ProposalResult.EmptyText, _svc.Submit("Message:none", null, "1").Result);
        Assert.Equal(ProposalResult.TextTooLong, _svc.Submit("Message:none", new string('а', ProposalService.MaxTextLength + 1), "1").Result);
        Assert.Equal(0, _validator.Calls);
        Assert.Equal(0, _proposals.GetActive().Count);
    }

    [Fact]
    public void Submit_ApprovedEntry_IsRejected() =>
        Assert.Equal(ProposalResult.EntryAlreadyApproved, _svc.Submit("Message:done", "Інше", "1").Result);

    [Fact]
    public void Submit_StructureErrors_AreReturnedAndNothingStored()
    {
        _validator.Result = new ProposalValidation(new[] { "Відсутня змінна $ent" }, Array.Empty<string>());

        ProposalOutcome outcome = _svc.Submit("Message:none", "Привіт", "1");

        Assert.Equal(ProposalResult.InvalidStructure, outcome.Result);
        Assert.Equal("Відсутня змінна $ent", outcome.Errors[0]);
        Assert.Equal(0, _proposals.GetActive().Count);
    }

    [Fact]
    public void Submit_Warnings_AreStoredWithProposal()
    {
        _validator.Result = new ProposalValidation(Array.Empty<string>(), new[] { "Функції відрізняються" });

        ProposalOutcome outcome = _svc.Submit("Message:none", "Привіт", "1");

        Assert.True(outcome.Success);
        Assert.Equal("Функції відрізняються", _proposals.GetForEntry("Message:none")[0].Warnings[0]);
    }

    [Fact]
    public void Submit_SameTextAsExistingCandidate_IsStoredAsSupport_IgnoringCaseAndSpaces()
    {
        ProposalOutcome outcome = _svc.Submit("Message:one", "  привіт ", "1");

        // «OK» → «OK»: іншого перекладу немає, тому той самий текст від іншого учасника — це підтримка.
        Assert.Equal(ProposalResult.AcceptedAsSupport, outcome.Result);
        Assert.True(outcome.Success);
        Assert.Equal("Привіт", outcome.ExistingText);
        Assert.Equal(1, _proposals.GetActive().Count);
    }

    [Fact]
    public void Submit_SameTextTwiceBySameAuthor_IsRejectedSecondTime()
    {
        ProposalOutcome first = _svc.Submit("Message:one", "Привіт", "1");
        Assert.Equal(ProposalResult.AcceptedAsSupport, first.Result);

        // Другий раз перевіряємо на каталозі, який уже бачить пропозицію автора (як у БД).
        var withProposal = new InMemoryEntryCatalog(new[]
        {
            new EntryDetails(
                new EntryInfo("Message:one", Array.Empty<string>(), 5, null, new[]
                {
                    Cand("a", "Привіт"),
                    new CandidateInfo("user:1", "Привіт", CandidateOrigin.User, "1", CandidateStatus.Active, true, T0),
                }, false, false, false, null, T0),
                "English", "H1", "f.ftl", 1),
        });
        var svc = new ProposalService(withProposal, _proposals, _validator, new FixedTime(T0));

        Assert.Equal(ProposalResult.DuplicateOwnProposal, svc.Submit("Message:one", "привіт", "1").Result);
    }

    [Fact]
    public void Submit_KeyWithoutPrefix_IsFound()
    {
        Assert.Equal(ProposalResult.Accepted, _svc.Submit("none", "Привіт", "1").Result);
        Assert.Equal("Message:none", _commands.Describe("none")!.EntryKey);
    }

    [Fact]
    public void Submit_SecondProposalFromSameAuthor_SupersedesFirst_OtherAuthorsUnaffected()
    {
        _svc.Submit("Message:none", "Перший", "1");
        _svc.Submit("Message:none", "Чужий", "2");
        _svc.Submit("Message:none", "Другий", "1");

        IReadOnlyList<TranslationProposal> all = _proposals.GetForEntry("Message:none");
        Assert.Equal(3, all.Count);
        Assert.Equal(ProposalStatus.Superseded, all[0].Status);
        Assert.Equal(ProposalStatus.Active, all[1].Status);
        Assert.Equal(ProposalStatus.Active, all[2].Status);
        Assert.Equal(new[] { "Чужий", "Другий" }, _proposals.GetActive().Select(p => p.Text).ToArray());
    }

    [Fact]
    public void ProposalMapper_OnlyActive_AndSuitableOnlyForSameSourceHash()
    {
        _svc.Submit("Message:none", "Перший", "1");
        _svc.Submit("Message:none", "Другий", "1");

        IReadOnlyList<CandidateInfo> fresh = ProposalMapper.ToCandidates(_proposals.GetForEntry("Message:none"), "H1");
        IReadOnlyList<CandidateInfo> stale = ProposalMapper.ToCandidates(_proposals.GetForEntry("Message:none"), "H2");

        Assert.Single(fresh);
        Assert.Equal("Другий", fresh[0].Text);
        Assert.Equal(CandidateOrigin.User, fresh[0].Origin);
        Assert.True(fresh[0].IsSuitable);
        Assert.True(fresh[0].Id.StartsWith(ProposalMapper.IdPrefix, StringComparison.Ordinal));
        Assert.False(stale[0].IsSuitable);
    }

    [Fact]
    public void Explain_CoversEveryResult()
    {
        foreach (ProposalResult result in Enum.GetValues<ProposalResult>())
        {
            Assert.False(ProposalService.Explain(result).StartsWith("Невідома"));
        }
    }

    [Fact]
    public void EntryToken_IsStableShortAndDistinct()
    {
        string a = EntryToken.Of("Message:a");

        Assert.Equal(a, EntryToken.Of("Message:a"));
        Assert.Equal(EntryToken.Length, a.Length);
        Assert.False(a == EntryToken.Of("Message:b"));
        IEntryCatalog catalog = _catalog; // типова реалізація FindByToken доступна лише через інтерфейс
        Assert.Equal("Message:two", catalog.FindByToken(EntryToken.Of("Message:two"))!.Info.EntryKey);
        Assert.Null(catalog.FindByToken("0000000000000000"));
    }

    [Fact]
    public void StartVoting_ByEntryKey_ChecksPreconditions()
    {
        VotePolicy policy = new();

        Assert.Equal(StartVotingResult.EntryNotFound, _commands.StartVoting("Message:missing", "admin", policy).Result);
        Assert.Equal(StartVotingResult.AlreadyApproved, _commands.StartVoting("Message:done", "admin", policy).Result);
        Assert.Equal(StartVotingResult.NotEnoughVariants, _commands.StartVoting("Message:none", "admin", policy).Result);
        Assert.Equal(StartVotingResult.NotEnoughVariants, _commands.StartVoting("Message:one", "admin", policy).Result);

        StartVotingOutcome started = _commands.StartVoting("Message:two", "admin", policy, "Оригінал: English");
        Assert.True(started.Success);
        Assert.Equal("Оригінал: English", started.Poll!.Description);
        Assert.Equal(2, started.Poll.Options.Count);
    }

    [Fact]
    public void StartVoting_AlreadyOpenForEntry_ReportsAlreadyVoting()
    {
        // Каталог у пам'яті статичний, тому стан «Voting» задаємо явно.
        var voting = new InMemoryEntryCatalog(new[]
        {
            new EntryDetails(new EntryInfo("Message:v", Array.Empty<string>(), 5, null, new[] { Cand("a", "А"), Cand("b", "Б") },
                true, false, false, null, T0), "English", "H1", null, null),
        });
        var svc = new EntryCommandService(voting, _flow, _decisions, new FixedTime(T0));

        Assert.Equal(StartVotingResult.AlreadyVoting, svc.StartVoting("Message:v", "admin", new VotePolicy()).Result);
    }

    [Fact]
    public void ApplyClosedPoll_WinningVote_CreatesDecision_AndIsIdempotent()
    {
        Poll poll = _commands.StartVoting("Message:two", "admin", new VotePolicy { MinVoters = 2 }).Poll!;
        string optionId = poll.Options[0].Id;
        Assert.True(_engine.Cast(poll, new Voter("u1"), new[] { optionId }).Success);
        Assert.True(_engine.Cast(poll, new Voter("u2"), new[] { optionId }).Success);
        _engine.Close(poll);

        DecisionOutcome first = _commands.ApplyClosedPoll(poll)!;
        DecisionOutcome second = _commands.ApplyClosedPoll(poll)!;

        Assert.Equal(DecisionReason.Applied, first.Reason);
        Assert.Equal(DecisionReason.AlreadyApplied, second.Reason);
        Assert.Equal(1, _decisions.GetHistory("Message:two").Count);
    }

    [Fact]
    public void ApplyClosedPoll_PollWithoutEntryKey_ReturnsNull()
    {
        Poll poll = _engine.CreatePoll(new CreatePollRequest
        {
            Title = "Загальне",
            CreatedBy = "admin",
            Policy = new VotePolicy(),
            Options = new[] { new PollOption("o1", "Так"), new PollOption("o2", "Ні") },
        });
        _engine.Close(poll);

        Assert.Null(_commands.ApplyClosedPoll(poll));
    }
}
