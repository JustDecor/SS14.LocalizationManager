using Localization.Core.Models;
using Localization.Database.Queries;

namespace Localization.Database.Tests;

public sealed class QueryTests
{
    private static readonly FtlScanResult English = FtlSample.Scan(("en.ftl", "a = Hello { $x }\nb = World\nc = Same\nd = Fourth\n"));

    private static async Task<TestDb> SeedAsync()
    {
        var db = new TestDb();
        await ImportHelpers.ImportMainAsync(db, English);
        // a: usable; b: лишився англійським (identical); c, d: кандидатів немає.
        FtlScanResult uk = FtlSample.Scan(("uk.ftl", "a = Привіт { $x }\nb = World\n"));
        await ImportHelpers.ImportCandidatesAsync(db, "uk", English, uk);
        return db;
    }

    [Fact]
    public async Task Summary_counts_entries_by_candidate_availability()
    {
        using TestDb db = await SeedAsync();
        using LocalizationDbContext ctx = db.CreateContext();

        CatalogSummary summary = await CatalogQueries.GetSummaryAsync(ctx);

        Assert.Equal(4, summary.TotalEntries);
        Assert.Equal(1, summary.WithUsableCandidate);
        Assert.Equal(1, summary.OnlyNonUsableCandidates);
        Assert.Equal(2, summary.WithoutAnyCandidate);
        Assert.Equal(1, summary.UsableCandidates);
        Assert.Equal(0, summary.StaleCandidates);
    }

    [Fact]
    public async Task Queue_lists_untranslated_and_available_entries_with_paging()
    {
        using TestDb db = await SeedAsync();
        using LocalizationDbContext ctx = db.CreateContext();

        IReadOnlyList<QueueItem> untranslated = await CatalogQueries.GetQueuePageAsync(ctx, QueueKind.Untranslated, 0, 10);
        Assert.Equal(new[] { "Message:b", "Message:c", "Message:d" }, untranslated.Select(i => i.EntryKey).ToArray());

        IReadOnlyList<QueueItem> secondPage = await CatalogQueries.GetQueuePageAsync(ctx, QueueKind.Untranslated, 1, 1);
        Assert.Equal("Message:c", Assert.Single(secondPage).EntryKey);

        QueueItem available = Assert.Single(await CatalogQueries.GetQueuePageAsync(ctx, QueueKind.CandidatesAvailable, 0, 10));
        Assert.Equal("Message:a", available.EntryKey);
        Assert.Equal(1, available.UsableCandidates);
        Assert.Equal(1, available.DistinctUsableTexts);
    }

    [Fact]
    public async Task Queue_can_be_filtered_by_tag()
    {
        using TestDb db = await SeedAsync();
        using LocalizationDbContext ctx = db.CreateContext();

        IReadOnlyList<QueueItem> withVariables = await CatalogQueries.GetQueuePageAsync(
            ctx, QueueKind.CandidatesAvailable, 0, 10, EntryTags.HasVariables);
        Assert.Equal("Message:a", Assert.Single(withVariables).EntryKey);

        IReadOnlyList<QueueItem> none = await CatalogQueries.GetQueuePageAsync(ctx, QueueKind.Untranslated, 0, 10, EntryTags.HasVariables);
        Assert.Empty(none);
    }

    [Fact]
    public async Task Queue_rejects_invalid_paging()
    {
        using TestDb db = await SeedAsync();
        using LocalizationDbContext ctx = db.CreateContext();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CatalogQueries.GetQueuePageAsync(ctx, QueueKind.Untranslated, -1, 10));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => CatalogQueries.GetQueuePageAsync(ctx, QueueKind.Untranslated, 0, 0));
    }
}
