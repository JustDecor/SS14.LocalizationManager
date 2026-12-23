using Localization.Database.Entities;
using Localization.Database.Polls;
using Localization.Database.Translation;
using Localization.Manager.Translation;
using Localization.Manager.Voting;

namespace Localization.Database.Tests;

/// <summary>Сховища стану адміністрування (показ, відхилення, теги, налаштування, аудит) на SQLite in-memory.</summary>
public sealed class AdminStateStoreTests
{
    private static DbEntryCatalog Catalog(TestDb db, IEntryShowStore? shows = null, ICandidateRejectionStore? rejections = null) =>
        new(db.CreateContext, new EfProposalStore(db.CreateContext), shows: shows, rejections: rejections);

    private static void SeedEntry(TestDb db)
    {
        using LocalizationDbContext ctx = db.CreateContext();
        Repository main = TestDb.NewRepository();
        ctx.Add(main);
        ctx.Add(TestDb.NewEntry());
        ctx.SaveChanges();
    }

    [Fact]
    public void EntryShows_RoundTrip_KeepLatest_AndQueueRespectsCooldown()
    {
        using var db = new TestDb();
        SeedEntry(db);
        var shows = new EfEntryShowStore(db.CreateContext);

        shows.MarkShown("Message:a", TestDb.Now);
        shows.MarkShown("Message:a", TestDb.Now.AddDays(-1)); // давніший час не перекриває новіший
        Assert.Equal(TestDb.Now, shows.GetLastShown("Message:a"));
        Assert.Null(shows.GetLastShown("Message:other"));

        DbEntryCatalog catalog = Catalog(db, shows);
        var options = new TranslationQueueOptions { RepeatShowInterval = TimeSpan.FromDays(7), PreferVariants = false };

        Assert.Empty(catalog.GetQueue(10, TestDb.Now.AddDays(1), options));
        Assert.Equal(TestDb.Now, catalog.All().Single().LastShownAt);
        Assert.Single(catalog.GetQueue(10, TestDb.Now.AddDays(8), options));

        shows.MarkShown("Message:new", TestDb.Now);
        Assert.Equal(TestDb.Now, shows.GetLastShown(new[] { "Message:a", "Message:new" })["Message:new"]);
    }

    [Fact]
    public void RejectedCandidates_AreExcluded_AndRestoreReopens()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Repository main = TestDb.NewRepository();
            Repository src = TestDb.NewRepository("src", RepositoryRole.TranslationSource);
            LocalizationEntry entry = TestDb.NewEntry();
            ctx.Add(main);
            ctx.Add(entry);
            ctx.Add(TestDb.NewCandidate(entry, src));
            ctx.SaveChanges();
        }

        var rejections = new EfCandidateRejectionStore(db.CreateContext);
        DbEntryCatalog catalog = Catalog(db, rejections: rejections);

        CandidateInfo before = catalog.Find("Message:a")!.Info.Candidates.Single();
        Assert.Equal(CandidateStatus.Active, before.Status);

        rejections.Reject("Message:a", before.Id, "42", "поганий варіант", TestDb.Now);

        EntryDetails rejected = catalog.Find("Message:a")!;
        Assert.Equal(CandidateStatus.Rejected, rejected.Info.Candidates.Single().Status);
        Assert.Equal(EntryState.Untranslated, EntryStateResolver.Resolve(rejected.Info));
        Assert.False(rejections.Restore("Message:a", "repo:missing"));

        Assert.Equal(1, rejections.RestoreAll("Message:a"));
        Assert.Equal(CandidateStatus.Active, catalog.Find("Message:a")!.Info.Candidates.Single().Status);
        Assert.Equal(0, rejections.RestoreAll("Message:a"));
    }

    [Fact]
    public void ManualReviewTag_SetsNeedsReviewState_AndCanBeRemoved()
    {
        using var db = new TestDb();
        SeedEntry(db);
        var tags = new EfEntryTagStore(db.CreateContext);
        DbEntryCatalog catalog = Catalog(db);

        Assert.False(tags.SetManualReview("Message:missing", true, "42", TestDb.Now));
        Assert.True(tags.SetManualReview("Message:a", true, "42", TestDb.Now));

        EntryDetails marked = catalog.Find("Message:a")!;
        Assert.Contains(TranslationQueue.ManualReviewTag, marked.Info.Tags);
        Assert.True(marked.Info.NeedsManualReview);
        Assert.Equal(EntryState.NeedsReview, EntryStateResolver.Resolve(marked.Info));

        Assert.True(tags.SetManualReview("Message:a", false, "42", TestDb.Now.AddMinutes(1)));
        Assert.Equal(EntryState.Untranslated, EntryStateResolver.Resolve(catalog.Find("Message:a")!.Info));
    }

    [Fact]
    public void RevokeDecision_ClearsApproval_AndKeepsHistory()
    {
        using var db = new TestDb();
        SeedEntry(db);
        var decisions = new EfDecisionStore(db.CreateContext);
        DbEntryCatalog catalog = Catalog(db);

        decisions.Add(new TranslationDecision("d1", "Message:a", "repo:1", "Готово", "hash-1", DecisionKind.Admin, TestDb.Now, "42", null, null));
        Assert.Equal(EntryState.Approved, EntryStateResolver.Resolve(catalog.Find("Message:a")!.Info));

        decisions.Add(new TranslationDecision("d2", "Message:a", "repo:1", "Готово", "hash-1", DecisionKind.Revoke, TestDb.Now.AddHours(1), "42", "скасовано", null));

        EntryDetails reopened = catalog.Find("Message:a")!;
        Assert.Null(reopened.Info.Approved);
        Assert.Equal(2, decisions.GetHistory("Message:a").Count);
        Assert.Equal(DecisionKind.Revoke, decisions.GetCurrent("Message:a")!.Kind);
    }

    [Fact]
    public void BotSettings_And_AuditLog_RoundTrip()
    {
        using var db = new TestDb();
        var settings = new EfBotSettingsStore(db.CreateContext);
        var audit = new EfAuditLog(db.CreateContext);

        Assert.Null(settings.Get("automation.enabled"));
        settings.Set("automation.enabled", "true", "42", TestDb.Now);
        settings.Set("automation.enabled", "false", "43", TestDb.Now.AddMinutes(5));
        settings.Set("automation.minutes", "30", "43", TestDb.Now.AddMinutes(5));

        Assert.Equal("false", settings.Get("automation.enabled"));
        Assert.Equal(2, settings.GetAll().Count);

        audit.Record(new AuditEntry("42", "approve", "Message:a", "варіант: repo:1", TestDb.Now));
        audit.Record(new AuditEntry("43", "automation", null, "увімкнено: false", TestDb.Now.AddMinutes(5)));
        audit.Record(new AuditEntry("43", "reopen", "Message:a", null, TestDb.Now.AddMinutes(10)));

        IReadOnlyList<AuditEntry> recent = audit.Recent(2);
        Assert.Equal(2, recent.Count);
        Assert.Equal("reopen", recent[0].Action);
        Assert.Equal("automation", recent[1].Action);
        Assert.Equal("Message:a", recent[0].EntryKey);
    }

    [Fact]
    public void AddingOptionToOpenPoll_Persists_AndSurvivesRestart()
    {
        using var db = new TestDb();
        var store = new EfPollStore(db.CreateContext);
        var engine = new VoteEngine(store: store);
        var registry = new PollRegistry(engine);
        Poll poll = registry.Create(new CreatePollRequest
        {
            Title = "Переклад",
            SubjectKey = "Message:a",
            CreatedBy = "admin",
            Options = new[] { new PollOption("o1", "A"), new PollOption("o2", "B") },
            Policy = new VotePolicy(),
        });

        Assert.Equal(AddOptionStatus.Added, engine.AddOption(poll, new PollOption("user:p9", "C")));
        Assert.Equal(AddOptionStatus.DuplicateOption, engine.AddOption(poll, new PollOption("user:p9", "C")));
        Assert.Equal(AddOptionStatus.InvalidOption, engine.AddOption(poll, new PollOption(" ", "X")));

        var restoredRegistry = new PollRegistry(new VoteEngine(store: store));
        restoredRegistry.RestoreFrom(store);
        Poll restored = restoredRegistry.Get(poll.Id)!;
        Assert.Equal(3, restored.Options.Count);
        Assert.Equal("C", restored.Options[2].Label);
    }
}
