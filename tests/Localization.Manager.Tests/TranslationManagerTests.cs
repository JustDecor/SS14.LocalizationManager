using Localization.Manager.Translation;

namespace Localization.Manager.Tests;

public class TranslationManagerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);

    private static CandidateInfo Cand(
        string id, string text = "Привіт", CandidateOrigin origin = CandidateOrigin.Repository,
        CandidateStatus status = CandidateStatus.Active, bool suitable = true, int ageDays = 10, string? source = "srv") =>
        new(id, text, origin, source, status, suitable, Now.AddDays(-ageDays));

    private static EntryInfo Entry(
        string key = "k", IReadOnlyList<CandidateInfo>? candidates = null, ApprovedTranslation? approved = null,
        bool voting = false, bool sourceChanged = false, bool manual = false, DateTimeOffset? shown = null,
        DateTimeOffset? stateChanged = null, int length = 10, string[]? tags = null) =>
        new(key, tags ?? Array.Empty<string>(), length, approved, candidates ?? Array.Empty<CandidateInfo>(),
            voting, sourceChanged, manual, shown, stateChanged ?? Now.AddDays(-30));

    // ---------- Стан ----------

    [Fact]
    public void State_NoCandidates_IsUntranslated() =>
        Assert.Equal(EntryState.Untranslated, EntryStateResolver.Resolve(Entry()));

    [Fact]
    public void State_RepositoryCandidate_IsCandidatesAvailable() =>
        Assert.Equal(EntryState.CandidatesAvailable, EntryStateResolver.Resolve(Entry(candidates: new[] { Cand("a") })));

    [Fact]
    public void State_UserCandidate_IsProposed() =>
        Assert.Equal(EntryState.Proposed,
            EntryStateResolver.Resolve(Entry(candidates: new[] { Cand("a"), Cand("b", origin: CandidateOrigin.User) })));

    [Fact]
    public void State_OnlyRejectedOrUnsuitable_IsUntranslated() =>
        Assert.Equal(EntryState.Untranslated, EntryStateResolver.Resolve(Entry(candidates: new[]
        {
            Cand("a", status: CandidateStatus.Rejected), Cand("b", suitable: false),
        })));

    [Fact]
    public void State_ActiveVoting_WinsOverEverything() =>
        Assert.Equal(EntryState.Voting,
            EntryStateResolver.Resolve(Entry(voting: true, approved: new ApprovedTranslation("a", "x", true))));

    [Fact]
    public void State_Approved_CurrentVsOutdated()
    {
        Assert.Equal(EntryState.Approved, EntryStateResolver.Resolve(Entry(approved: new ApprovedTranslation("a", "x", true))));
        Assert.Equal(EntryState.Outdated, EntryStateResolver.Resolve(Entry(approved: new ApprovedTranslation("a", "x", false))));
    }

    [Fact]
    public void State_ManualReviewFlag_IsNeedsReview() =>
        Assert.Equal(EntryState.NeedsReview, EntryStateResolver.Resolve(Entry(manual: true)));

    // ---------- Черга ----------

    [Fact]
    public void Queue_FollowsSpecPriorityOrder()
    {
        var entries = new[]
        {
            Entry("e5", approved: new ApprovedTranslation("a", "x", true)),                                   // 5
            Entry("e4", candidates: new[] { Cand("r", status: CandidateStatus.Rejected) }),                    // 4
            Entry("e3", candidates: new[] { Cand("c") }),                                                      // 3
            Entry("e2"),                                                                                       // 2
            Entry("e1", approved: new ApprovedTranslation("a", "x", false)),                                   // 1
        };

        IReadOnlyList<QueueItem> queue = TranslationQueue.Build(entries, Now, new TranslationQueueOptions { PreferVariants = false });

        Assert.Equal(new[] { "e1", "e2", "e3", "e4", "e5" }, queue.Select(i => i.Entry.EntryKey).ToArray());
        Assert.Equal(
            new[] { QueuePriority.SourceChanged, QueuePriority.NoCandidates, QueuePriority.CandidatesNotApproved,
                    QueuePriority.NeedsNewVariant, QueuePriority.NotYetShown },
            queue.Select(i => i.Priority).ToArray());
    }

    [Fact]
    public void Queue_SkipsVotingAndAlreadyShownApproved()
    {
        var entries = new[]
        {
            Entry("voting", voting: true),
            Entry("done", approved: new ApprovedTranslation("a", "x", true), shown: Now.AddDays(-100)),
        };
        Assert.Empty(TranslationQueue.Build(entries, Now));
    }

    [Fact]
    public void Queue_SourceChangedFlag_RaisesPriorityToFirst()
    {
        var queue = TranslationQueue.Build(new[] { Entry("a"), Entry("b", sourceChanged: true) }, Now);
        Assert.Equal("b", queue[0].Entry.EntryKey);
        Assert.Equal(QueuePriority.SourceChanged, queue[0].Priority);
    }

    [Fact]
    public void Queue_Cooldown_HidesRecentlyShown_UnlessStateChanged()
    {
        EntryInfo recent = Entry("r", shown: Now.AddDays(-2), stateChanged: Now.AddDays(-5));
        EntryInfo changed = Entry("c", shown: Now.AddDays(-2), stateChanged: Now.AddDays(-1));
        EntryInfo old = Entry("o", shown: Now.AddDays(-8), stateChanged: Now.AddDays(-20));

        var queue = TranslationQueue.Build(new[] { recent, changed, old }, Now);

        Assert.Equal(new[] { "c", "o" }, queue.Select(i => i.Entry.EntryKey).OrderBy(k => k, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Queue_WithinPriority_ShorterFirst_ManualReviewTagLast_Deterministic()
    {
        var entries = new[]
        {
            Entry("long", length: 500),
            Entry("manual", length: 1, tags: new[] { "ManualReview" }),
            Entry("short-b", length: 5),
            Entry("short-a", length: 5),
        };

        var keys = TranslationQueue.Build(entries, Now).Select(i => i.Entry.EntryKey).ToArray();

        Assert.Equal(new[] { "short-a", "short-b", "long", "manual" }, keys);
    }

    [Fact]
    public void Queue_PrefersMoreVariants_OverPriority()
    {
        var entries = new[]
        {
            Entry("few", candidates: new[] { Cand("a", "Один") }, length: 1),
            Entry("many", candidates: new[] { Cand("b", "Один"), Cand("c", "Два"), Cand("d", "Три") }, length: 300),
            Entry("none"),
        };

        var keys = TranslationQueue.Build(entries, Now).Select(i => i.Entry.EntryKey).ToArray();

        // Кількість варіантів головніша за пріоритет: запис без варіантів (пріоритет 2) — останній.
        Assert.Equal(new[] { "many", "few", "none" }, keys);
    }

    [Fact]
    public void Queue_PrefersMoreVariants_ThenPriority()
    {
        var entries = new[]
        {
            Entry("changed", sourceChanged: true, candidates: new[] { Cand("a", "Один") }),
            Entry("normal", candidates: new[] { Cand("b", "Один"), Cand("c", "Два") }),
        };

        var keys = TranslationQueue.Build(entries, Now).Select(i => i.Entry.EntryKey).ToArray();

        Assert.Equal(new[] { "normal", "changed" }, keys);
    }

    [Fact]
    public void Queue_PreferVariantsOff_KeepsLengthOrder()
    {
        var entries = new[]
        {
            Entry("many", candidates: new[] { Cand("b", "Один"), Cand("c", "Два"), Cand("d", "Три") }, length: 300),
            Entry("few", candidates: new[] { Cand("a", "Один") }, length: 1),
        };

        var keys = TranslationQueue.Build(entries, Now, new TranslationQueueOptions { PreferVariants = false })
            .Select(i => i.Entry.EntryKey).ToArray();

        Assert.Equal(new[] { "few", "many" }, keys);
    }

    [Fact]
    public void Queue_MinVariants_FiltersEntriesWithFewerVariants()
    {
        var entries = new[]
        {
            Entry("many", candidates: new[] { Cand("b", "Один"), Cand("c", "Два") }),
            Entry("few", candidates: new[] { Cand("a", "Один") }),
            Entry("none"),
        };

        var queue = TranslationQueue.Build(entries, Now, new TranslationQueueOptions { MinVariants = 2 });

        Assert.Equal(new[] { "many" }, queue.Select(i => i.Entry.EntryKey).ToArray());
    }

    [Fact]
    public void VariantCount_CountsDistinctSuitableTextsOnly()
    {
        var entry = Entry(candidates: new[]
        {
            Cand("a", "ОК"), Cand("b", "ОК"), Cand("c", "Гаразд"),
            Cand("d", "Старий", status: CandidateStatus.Rejected), Cand("e", "Копія", suitable: false),
        });

        Assert.Equal(2, TranslationQueue.VariantCount(entry));
    }

    [Fact]
    public void Queue_Limit_IsApplied()
    {
        var entries = Enumerable.Range(0, 5).Select(i => Entry("k" + i)).ToArray();
        Assert.Equal(2, TranslationQueue.Build(entries, Now, limit: 2).Count);
        Assert.Empty(TranslationQueue.Build(entries, Now, limit: 0));
    }

    // ---------- Вибір кандидатів ----------

    [Fact]
    public void Select_CurrentApproved_IsPrimary_AndHidesOthers()
    {
        var approved = new ApprovedTranslation("a", "Затверджено", true);
        CandidateView view = CandidateSelector.Select(Entry(approved: approved, candidates: new[] { Cand("x") }));
        Assert.Equal(approved, view.Primary);
        Assert.Empty(view.Groups);
    }

    [Fact]
    public void Select_Outdated_ShowsCandidatesAndKeepsPreviousAsContext()
    {
        var approved = new ApprovedTranslation("a", "Старе", false);
        CandidateView view = CandidateSelector.Select(Entry(approved: approved, candidates: new[] { Cand("x") }));
        Assert.Null(view.Primary);
        Assert.Equal(approved, view.PreviousApproved);
        Assert.Single(view.Groups);
    }

    [Fact]
    public void Select_ExcludesRejectedAndUnsuitable()
    {
        CandidateView view = CandidateSelector.Select(Entry(candidates: new[]
        {
            Cand("ok"), Cand("rej", "Інше", status: CandidateStatus.Rejected), Cand("bad", "Третє", suitable: false),
        }));
        Assert.Equal("ok", Assert.Single(Assert.Single(view.Groups).Members).Id);
    }

    [Fact]
    public void Select_GroupsSimilarTexts_ButKeepsEveryOrigin()
    {
        CandidateView view = CandidateSelector.Select(Entry(candidates: new[]
        {
            Cand("repo1", "Привіт,  світе", CandidateOrigin.Repository, source: "A", ageDays: 5),
            Cand("repo2", "привіт, світе", CandidateOrigin.Repository, source: "B", ageDays: 4),
            Cand("user", "Привіт, світе", CandidateOrigin.User, source: null, ageDays: 1),
            Cand("other", "Вітаю", CandidateOrigin.Repository, source: "C"),
        }));

        Assert.Equal(2, view.Groups.Count);
        CandidateGroup biggest = view.Groups[0];
        Assert.Equal(new[] { "user", "repo1", "repo2" }, biggest.Members.Select(m => m.Id).ToArray());
        Assert.Contains(biggest.Members, m => m.SourceName == "B");
    }
}
