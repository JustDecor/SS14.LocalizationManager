using Localization.Core.Models;
using Localization.Database.Entities;
using Localization.Database.Import;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

public sealed class SourceImportTests
{
    [Fact]
    public async Task New_entries_are_added_with_revision_and_automatic_tags()
    {
        using var db = new TestDb();
        FtlScanResult scan = FtlSample.Scan(("a.ftl", "a = Hello\nb = { $x } items\n    .desc = Desc\n"));

        SourceImportSummary summary = await ImportHelpers.ImportMainAsync(db, scan);

        Assert.Equal(scan.Entries.Count, summary.Added);
        Assert.True(scan.Entries.Count >= 3);
        using LocalizationDbContext ctx = db.CreateContext();
        Assert.Equal(scan.Entries.Count, ctx.LocalizationEntries.Count());
        Assert.Equal(scan.Entries.Count, ctx.EntrySourceRevisions.Count());
        Assert.All(ctx.LocalizationEntries.ToList(), e => Assert.True(e.IsCurrent && e.LastSeenScanId is not null));
        Assert.True(ctx.LocalizationEntryTags.Any(t => t.Entry.EntryKey == "Message:b" && t.Tag.Name == EntryTags.HasVariables));
        Assert.True(ctx.TranslationTags.Single(t => t.Name == EntryTags.HasVariables).IsAutomatic);
    }

    [Fact]
    public async Task Reimporting_identical_source_changes_nothing_except_last_seen()
    {
        using var db = new TestDb();
        FtlScanResult scan = FtlSample.Scan(("a.ftl", "a = Hello\nb = World\n"));
        await ImportHelpers.ImportMainAsync(db, scan);

        SourceImportSummary second = await ImportHelpers.ImportMainAsync(db, scan);

        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.SourceChanged);
        Assert.Equal(scan.Entries.Count, second.Unchanged);
        using LocalizationDbContext ctx = db.CreateContext();
        Assert.Equal(scan.Entries.Count, ctx.EntrySourceRevisions.Count());
        int latestScanId = ctx.RepositoryScans.Max(s => s.Id);
        Assert.All(ctx.LocalizationEntries.ToList(), e => Assert.Equal(latestScanId, e.LastSeenScanId));
    }

    [Fact]
    public async Task Changed_source_adds_revision_and_keeps_the_old_one()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("a.ftl", "a = Hello\n")));

        SourceImportSummary summary = await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("a.ftl", "a = Hello there\n")));

        Assert.Equal(1, summary.SourceChanged);
        using LocalizationDbContext ctx = db.CreateContext();
        LocalizationEntry entry = ctx.LocalizationEntries.Single();
        Assert.Equal("Hello there", entry.SourceText);
        List<EntrySourceRevision> revisions = ctx.EntrySourceRevisions.Where(r => r.EntryId == entry.Id).ToList();
        Assert.Equal(2, revisions.Count);
        Assert.Equal(2, revisions.Select(r => r.SourceHash).Distinct().Count());
        Assert.Contains(revisions, r => r.SourceText == "Hello");
        Assert.Contains(revisions, r => r.SourceText == "Hello there" && r.SourceHash == entry.SourceHash);
    }

    [Fact]
    public async Task Missing_entry_is_marked_not_current_and_reactivated_without_new_revision()
    {
        using var db = new TestDb();
        FtlScanResult both = FtlSample.Scan(("a.ftl", "a = Hello\nb = World\n"));
        FtlScanResult onlyA = FtlSample.Scan(("a.ftl", "a = Hello\n"));
        await ImportHelpers.ImportMainAsync(db, both);

        SourceImportSummary removed = await ImportHelpers.ImportMainAsync(db, onlyA);
        Assert.Equal(1, removed.MarkedNotCurrent);
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Assert.False(ctx.LocalizationEntries.Single(e => e.EntryKey == "Message:b").IsCurrent);
            Assert.Equal(2, ctx.LocalizationEntries.Count());
        }

        SourceImportSummary back = await ImportHelpers.ImportMainAsync(db, both);
        Assert.Equal(1, back.Reactivated);
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            LocalizationEntry b = ctx.LocalizationEntries.Single(e => e.EntryKey == "Message:b");
            Assert.True(b.IsCurrent);
            Assert.Equal(1, ctx.EntrySourceRevisions.Count(r => r.EntryId == b.Id));
        }
    }

    [Fact]
    public async Task Incomplete_scan_does_not_mark_missing_entries()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("a.ftl", "a = Hello\nb = World\n")));

        SourceImportSummary summary = await ImportHelpers.ImportMainAsync(
            db, FtlSample.Scan(("a.ftl", "a = Hello\n")), markMissing: false);

        Assert.Equal(0, summary.MarkedNotCurrent);
        using LocalizationDbContext ctx = db.CreateContext();
        Assert.All(ctx.LocalizationEntries.ToList(), e => Assert.True(e.IsCurrent));
    }

    [Fact]
    public async Task Moved_entry_updates_location_without_new_revision()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("one.ftl", "a = Hello\n")));

        SourceImportSummary summary = await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("two.ftl", "\n\na = Hello\n")));

        Assert.Equal(1, summary.Moved);
        using LocalizationDbContext ctx = db.CreateContext();
        LocalizationEntry entry = ctx.LocalizationEntries.Single();
        Assert.Equal("two.ftl", entry.RelativeFilePath);
        Assert.Equal(1, ctx.EntrySourceRevisions.Count());
    }

    [Fact]
    public async Task Tag_sync_follows_the_source_but_keeps_manual_tags()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("a.ftl", "a = Hi { $x }\n")));
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            var manual = new TranslationTag { Name = "Custom", IsAutomatic = false };
            LocalizationEntry entry = ctx.LocalizationEntries.Single();
            ctx.LocalizationEntryTags.Add(new LocalizationEntryTag { EntryId = entry.Id, Tag = manual, AddedAt = TestDb.Now, AddedBy = "1234" });
            ctx.SaveChanges();
        }

        await ImportHelpers.ImportMainAsync(db, FtlSample.Scan(("a.ftl", "a = Hi\n")));

        using LocalizationDbContext check = db.CreateContext();
        string[] names = check.LocalizationEntryTags.Select(t => t.Tag.Name).ToArray();
        Assert.Contains("Custom", names);
        Assert.DoesNotContain(EntryTags.HasVariables, names);
    }
}
