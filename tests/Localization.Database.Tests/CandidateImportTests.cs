using Localization.Core.Models;
using Localization.Database.Entities;
using Localization.Database.Import;
using Localization.Database.Queries;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

public sealed class CandidateImportTests
{
    private static readonly FtlScanResult English = FtlSample.Scan(("en.ftl", "a = Hello\nb = World\nc = Same\n"));

    [Fact]
    public async Task Candidates_are_imported_with_quality_commit_and_source_hash()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        FtlScanResult uk = FtlSample.Scan(("uk.ftl", "a = Привіт\nb = World\nz = Зайве\n"));

        CandidateImportSummary summary = await ImportHelpers.ImportCandidatesAsync(db, "uk", English, uk);

        Assert.Equal(2, summary.Added);
        using LocalizationDbContext ctx = db.CreateContext();
        List<ServerTranslationCandidate> candidates = ctx.ServerTranslationCandidates.Include(c => c.Entry).ToList();
        Assert.Equal(2, candidates.Count);
        ServerTranslationCandidate a = candidates.Single(c => c.Entry.EntryKey == "Message:a");
        Assert.Equal(CandidateQuality.Usable, a.Quality);
        Assert.Equal("Привіт", a.Text);
        Assert.Equal("src-commit", a.CommitHash);
        Assert.Equal(a.Entry.SourceHash, a.SourceHashAtImport);
        Assert.False(string.IsNullOrEmpty(a.TextHash));
        Assert.Equal(CandidateQuality.IdenticalToSource, candidates.Single(c => c.Entry.EntryKey == "Message:b").Quality);
    }

    [Fact]
    public async Task Reimporting_unchanged_candidates_only_refreshes_last_seen()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        FtlScanResult uk = FtlSample.Scan(("uk.ftl", "a = Привіт\nb = Світ\n"));
        await ImportHelpers.ImportCandidatesAsync(db, "uk", English, uk);

        CandidateImportSummary second = await ImportHelpers.ImportCandidatesAsync(db, "uk", English, uk, commit: "src-commit-2");

        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.Changed);
        Assert.Equal(2, second.Unchanged);
        using LocalizationDbContext ctx = db.CreateContext();
        Assert.Equal(2, ctx.ServerTranslationCandidates.Count());
        Assert.All(ctx.ServerTranslationCandidates.ToList(), c => Assert.Equal("src-commit-2", c.CommitHash));
    }

    [Fact]
    public async Task Changed_candidate_text_updates_the_single_row()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        await ImportHelpers.ImportCandidatesAsync(db, "uk", English, FtlSample.Scan(("uk.ftl", "a = Привіт\n")));

        CandidateImportSummary summary = await ImportHelpers.ImportCandidatesAsync(
            db, "uk", English, FtlSample.Scan(("uk.ftl", "a = Вітаю\n")));

        Assert.Equal(1, summary.Changed);
        using LocalizationDbContext ctx = db.CreateContext();
        Assert.Equal("Вітаю", ctx.ServerTranslationCandidates.Single().Text);
    }

    [Fact]
    public async Task Missing_candidate_is_marked_not_current_unless_scan_is_incomplete()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        await ImportHelpers.ImportCandidatesAsync(db, "uk", English, FtlSample.Scan(("uk.ftl", "a = Привіт\nb = Світ\n")));
        FtlScanResult onlyA = FtlSample.Scan(("uk.ftl", "a = Привіт\n"));

        CandidateImportSummary incomplete = await ImportHelpers.ImportCandidatesAsync(db, "uk", English, onlyA, markMissing: false);
        Assert.Equal(0, incomplete.MarkedNotCurrent);

        CandidateImportSummary complete = await ImportHelpers.ImportCandidatesAsync(db, "uk", English, onlyA);
        Assert.Equal(1, complete.MarkedNotCurrent);
        using LocalizationDbContext ctx = db.CreateContext();
        Assert.Equal(2, ctx.ServerTranslationCandidates.Count());
        Assert.False(ctx.ServerTranslationCandidates.Single(c => c.Entry.EntryKey == "Message:b").IsCurrent);
    }

    [Fact]
    public async Task Candidate_for_unknown_catalog_entry_is_skipped()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        FtlScanResult uk = FtlSample.Scan(("uk.ftl", "z = Зайве\n"));
        FtlEntry stray = uk.Entries.Single();

        using LocalizationDbContext ctx = db.CreateContext();
        (int repositoryId, int scanId) = await ImportHelpers.NewScanAsync(ctx, "uk", RepositoryRole.TranslationSource, "c");
        CandidateImportSummary summary = await new CandidateImporter().ImportAsync(
            ctx,
            repositoryId,
            scanId,
            "c",
            new[] { new CandidateImportItem(stray.EntryKey, stray, CandidateQuality.Usable, null) },
            markMissingAsNotCurrent: true,
            TestDb.Now);

        Assert.Equal(1, summary.SkippedUnknownEntry);
        Assert.Equal(0, summary.Added);
    }

    [Fact]
    public async Task Candidate_becomes_stale_when_english_changes_and_fresh_after_reimport()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        FtlScanResult uk = FtlSample.Scan(("uk.ftl", "a = Привіт\n"));
        await ImportHelpers.ImportCandidatesAsync(db, "uk", English, uk);

        FtlScanResult newEnglish = FtlSample.Scan(("en.ftl", "a = Hello there\nb = World\nc = Same\n"));
        await ImportHelpers.ImportMainAsync(db, newEnglish);
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Assert.Equal(1, (await CatalogQueries.GetSummaryAsync(ctx)).StaleCandidates);
            IReadOnlyList<CandidateGroup> groups = await CatalogQueries.GetCandidateGroupsAsync(ctx, "Message:a");
            Assert.True(groups.Single().IsStale);
        }

        await ImportHelpers.ImportCandidatesAsync(db, "uk", newEnglish, uk);
        using (LocalizationDbContext ctx = db.CreateContext())
        {
            Assert.Equal(0, (await CatalogQueries.GetSummaryAsync(ctx)).StaleCandidates);
        }
    }

    [Fact]
    public async Task Same_text_from_two_repositories_is_one_group_with_two_repositories()
    {
        using var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        FtlScanResult uk = FtlSample.Scan(("uk.ftl", "a = Привіт\n"));
        await ImportHelpers.ImportCandidatesAsync(db, "repo-one", English, uk);
        await ImportHelpers.ImportCandidatesAsync(db, "repo-two", English, uk);
        await ImportHelpers.ImportCandidatesAsync(db, "repo-three", English, FtlSample.Scan(("uk.ftl", "a = Вітаю\n")));

        using LocalizationDbContext ctx = db.CreateContext();
        IReadOnlyList<CandidateGroup> groups = await CatalogQueries.GetCandidateGroupsAsync(ctx, "Message:a");

        Assert.Equal(2, groups.Count);
        Assert.Equal(new[] { "repo-one", "repo-two" }, groups[0].Repositories.ToArray());
        Assert.Equal("Привіт", groups[0].Text);
        Assert.Equal(new[] { "repo-three" }, groups[1].Repositories.ToArray());
    }
}
