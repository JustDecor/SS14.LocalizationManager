using Localization.Database.Entities;
using Localization.Database.Translation;
using Localization.Manager.Translation;

namespace Localization.Database.Tests;

/// <summary>SQLite in-memory (не PostgreSQL).</summary>
public class ProposalAndCatalogTests
{
    private static TranslationProposal Proposal(string id, string author, string text = "Привіт") =>
        new(id, "Message:a", text, "hash-1", author, ProposalStatus.Active, TestDb.Now, new[] { "w" });

    [Fact]
    public void EfProposalStore_Add_SupersedesSameAuthorOnly_AndRoundTrips()
    {
        using var db = new TestDb();
        var store = new EfProposalStore(db.CreateContext);

        store.Add(Proposal("p1", "1", "Перший"));
        store.Add(Proposal("p2", "2", "Чужий"));
        store.Add(Proposal("p3", "1", "Другий"));

        IReadOnlyList<TranslationProposal> all = store.GetForEntry("Message:a");
        Assert.Equal(3, all.Count);
        Assert.Equal(ProposalStatus.Superseded, all[0].Status);
        Assert.Equal(new[] { "p2", "p3" }, store.GetActive().Select(p => p.Id).ToArray());
        Assert.Equal("w", all[0].Warnings[0]);
    }

    [Fact]
    public void DbEntryCatalog_Find_ReturnsEntryWithRepositoryCandidateAndUserProposal()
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

        var proposals = new EfProposalStore(db.CreateContext);
        var catalog = new DbEntryCatalog(db.CreateContext, proposals);
        proposals.Add(Proposal("p1", "7", "Вітаю"));

        EntryDetails details = catalog.Find("Message:a")!;

        Assert.Equal("hash-1", details.SourceHash);
        Assert.Equal(2, details.Info.Candidates.Count);
        Assert.Equal(EntryState.Proposed, EntryStateResolver.Resolve(details.Info));
        Assert.Null(catalog.Find("Message:missing"));
        Assert.Equal("Message:a", catalog.FindByToken(EntryToken.Of("Message:a"))!.Info.EntryKey);
        Assert.Single(catalog.All());
    }

    [Fact]
    public void DbEntryCatalog_Decision_MakesEntryApproved_ThenOutdatedWhenSourceChanges()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            ctx.Add(TestDb.NewRepository());
            ctx.Add(TestDb.NewEntry());
            ctx.SaveChanges();
        }

        var decisions = new EfDecisionStore(db.CreateContext);
        var catalog = new DbEntryCatalog(db.CreateContext, new EfProposalStore(db.CreateContext));
        decisions.Add(new TranslationDecision("d1", "Message:a", "user:x", "Готово", "hash-1", DecisionKind.Admin, TestDb.Now, "1", null, null));

        Assert.Equal(EntryState.Approved, EntryStateResolver.Resolve(catalog.Find("Message:a")!.Info));

        using (LocalizationDbContext ctx = db.CreateContext())
        {
            ctx.LocalizationEntries.Single().SourceHash = "hash-2";
            ctx.SaveChanges();
        }

        Assert.Equal(EntryState.Outdated, EntryStateResolver.Resolve(catalog.Find("Message:a")!.Info));
    }
}
