using Localization.Core.Enums;
using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void Model_has_all_stage3a_tables_and_they_are_queryable()
    {
        using var db = new TestDb();
        using LocalizationDbContext ctx = db.CreateContext();

        string[] tables = ctx.Model.GetEntityTypes().Select(e => e.GetTableName()!).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(
            new[]
            {
                "AuditLog", "BotSettings", "CandidateRejections", "EntryShows", "EntrySourceRevisions", "LocalizationEntries",
                "LocalizationEntryTags", "PollBallots", "PollMetadata", "PollResults", "Polls", "ProgressSnapshots", "Repositories",
                "RepositoryScans", "ServerTranslationCandidates", "TranslationDecisions", "TranslationProposals", "TranslationTags",
            },
            tables);

        Assert.Equal(0, ctx.Repositories.Count());
        Assert.Equal(0, ctx.RepositoryScans.Count());
        Assert.Equal(0, ctx.LocalizationEntries.Count());
        Assert.Equal(0, ctx.EntrySourceRevisions.Count());
        Assert.Equal(0, ctx.ServerTranslationCandidates.Count());
        Assert.Equal(0, ctx.TranslationTags.Count());
        Assert.Equal(0, ctx.LocalizationEntryTags.Count());
    }

    [Fact]
    public void Entry_roundtrips_cyrillic_and_large_text()
    {
        using var db = new TestDb();
        string big = new('x', 200_000);
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            LocalizationEntry entry = TestDb.NewEntry();
            entry.SourceText = "Привіт, світе: ґєії";
            entry.AstJson = big;
            ctx.LocalizationEntries.Add(entry);
            ctx.SaveChanges();
        }

        using (LocalizationDbContext ctx = db.CreateContext())
        {
            LocalizationEntry loaded = ctx.LocalizationEntries.Single();
            Assert.Equal("Привіт, світе: ґєії", loaded.SourceText);
            Assert.Equal(big.Length, loaded.AstJson.Length);
            Assert.True(loaded.IsCurrent);
        }
    }

    [Fact]
    public void Enums_are_stored_as_text()
    {
        using var db = new TestDb();
        using LocalizationDbContext ctx = db.CreateContext();
        Repository repository = TestDb.NewRepository("src", RepositoryRole.TranslationSource);
        RepositoryScan scan = TestDb.NewScan(repository);
        scan.Status = ScanStatus.CompletedWithErrors;
        LocalizationEntry entry = TestDb.NewEntry();
        entry.EntryKind = EntryKind.MessageAttribute;
        entry.EntryKey = "MessageAttribute:a:desc";
        ServerTranslationCandidate candidate = TestDb.NewCandidate(entry, repository);
        candidate.Quality = CandidateQuality.IdenticalToSource;
        ctx.AddRange(repository, scan, entry, candidate);
        ctx.SaveChanges();

        Assert.Equal("TranslationSource", ctx.Database.SqlQueryRaw<string>("SELECT \"Role\" AS \"Value\" FROM \"Repositories\"").Single());
        Assert.Equal("CompletedWithErrors", ctx.Database.SqlQueryRaw<string>("SELECT \"Status\" AS \"Value\" FROM \"RepositoryScans\"").Single());
        Assert.Equal("MessageAttribute", ctx.Database.SqlQueryRaw<string>("SELECT \"EntryKind\" AS \"Value\" FROM \"LocalizationEntries\"").Single());
        Assert.Equal("IdenticalToSource", ctx.Database.SqlQueryRaw<string>("SELECT \"Quality\" AS \"Value\" FROM \"ServerTranslationCandidates\"").Single());
    }
}
