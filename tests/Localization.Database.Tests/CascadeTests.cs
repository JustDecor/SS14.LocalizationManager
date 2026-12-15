using Localization.Database.Entities;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

public sealed class CascadeTests
{
    private static void Seed(LocalizationDbContext ctx)
    {
        Repository main = TestDb.NewRepository("main");
        Repository source = TestDb.NewRepository("src", RepositoryRole.TranslationSource);
        RepositoryScan mainScan = TestDb.NewScan(main);
        RepositoryScan sourceScan = TestDb.NewScan(source);
        LocalizationEntry entry = TestDb.NewEntry();
        entry.LastSeenScan = mainScan;
        entry.Revisions.Add(new EntrySourceRevision
        {
            SourceHash = "hash-1",
            SourceText = "A",
            RawSource = "a = A",
            AstJson = "{}",
            StructureSignature = "s",
            Scan = mainScan,
            CommitHash = new string('a', 40),
            RecordedAt = TestDb.Now,
        });
        ServerTranslationCandidate candidate = TestDb.NewCandidate(entry, source);
        candidate.LastSeenScan = sourceScan;
        entry.Tags.Add(new LocalizationEntryTag { Tag = new TranslationTag { Name = "Multiline", IsAutomatic = true }, AddedAt = TestDb.Now });
        ctx.AddRange(main, source, mainScan, sourceScan, entry, candidate);
        ctx.SaveChanges();
    }

    [Fact]
    public void Deleting_entry_removes_revisions_candidates_and_tag_links_but_keeps_tag()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Seed(ctx);
        }

        using LocalizationDbContext check = db.CreateContext();
        check.LocalizationEntries.ExecuteDelete();

        Assert.Equal(0, check.EntrySourceRevisions.Count());
        Assert.Equal(0, check.ServerTranslationCandidates.Count());
        Assert.Equal(0, check.LocalizationEntryTags.Count());
        Assert.Equal(1, check.TranslationTags.Count());
        Assert.Equal(2, check.Repositories.Count());
    }

    [Fact]
    public void Deleting_repository_removes_its_scans_and_candidates_but_keeps_entries()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Seed(ctx);
        }

        using LocalizationDbContext check = db.CreateContext();
        check.Repositories.Where(r => r.Name == "src").ExecuteDelete();

        Assert.Equal(0, check.ServerTranslationCandidates.Count());
        Assert.Equal(1, check.RepositoryScans.Count());
        Assert.Equal(1, check.LocalizationEntries.Count());
    }

    [Fact]
    public void Deleting_scan_keeps_entries_and_revisions_and_nulls_the_reference()
    {
        using var db = new TestDb();
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Seed(ctx);
        }

        using LocalizationDbContext check = db.CreateContext();
        check.RepositoryScans.Where(s => s.Repository.Name == "main").ExecuteDelete();

        LocalizationEntry entry = check.LocalizationEntries.Single();
        Assert.Null(entry.LastSeenScanId);
        EntrySourceRevision revision = check.EntrySourceRevisions.Single();
        Assert.Null(revision.ScanId);
        Assert.Equal("hash-1", revision.SourceHash);
    }
}
