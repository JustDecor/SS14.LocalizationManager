using Localization.Cli;
using Localization.Core.Enums;
using Localization.Database.Entities;
using Localization.Database.Queries;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Matching;
using Localization.RepositoryScanner.Scanning;
using Microsoft.EntityFrameworkCore;

namespace Localization.Database.Tests;

/// <summary>Сканування через RepositoryScanService (підміна git) з імпортом у SQLite через ScanImportBridge.</summary>
public sealed class BridgeEndToEndTests
{
    private static string Write(string root, string name, string ftl)
    {
        string dir = Path.Combine(root, name, "loc");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "f.ftl"), ftl);
        return dir;
    }

    private static RepositorySource Source(string name) => new()
    {
        Name = name,
        GitUrl = "https://example.com/" + name + ".git",
        Branch = "master",
        LocalePath = "loc",
    };

    private static async Task<RepositoryScanReport> RunAsync(TestDb db, string root, params string[] failing)
    {
        var config = new RepositoryConfig
        {
            Main = Source("main"),
            Sources = new[] { Source("one"), Source("two"), Source("broken") },
        };
        using LocalizationDbContext ctx = db.CreateContext();
        var bridge = new ScanImportBridge(ctx);
        var options = new ScanRunOptions { OnSourceScanned = bridge.HandleAsync };
        return await new RepositoryScanService(new FakeSyncer(root, failing)).RunAsync(config, root, options, CancellationToken.None);
    }

    [Fact]
    public async Task Full_run_imports_main_candidates_and_records_every_scan_and_is_repeatable()
    {
        string root = Path.Combine(Path.GetTempPath(), "ss14loc-bridge-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(root, "main", "a = Hello\nb = World\nc = Third\n");
            Write(root, "one", "a = Привіт\nb = World\n");
            Write(root, "two", "a = Привіт\nb = Світ\n");
            using var db = new TestDb();

            RepositoryScanReport first = await RunAsync(db, root, "broken");

            Assert.Equal(ScanStatus.CompletedWithErrors, first.Status); // "broken" не синхронізувався
            using (LocalizationDbContext ctx = db.CreateContext())
            {
                Assert.Equal(4, ctx.Repositories.Count());
                Assert.Equal(RepositoryRole.Main, ctx.Repositories.Single(r => r.Name == "main").Role);
                Assert.Equal(4, ctx.RepositoryScans.Count());
                Assert.Equal(ScanStatus.Failed, ctx.RepositoryScans.Single(s => s.Repository.Name == "broken").Status);
                Assert.Equal(3, ctx.LocalizationEntries.Count());
                Assert.Equal(4, ctx.ServerTranslationCandidates.Count()); // one: a,b; two: a,b
                CatalogSummary summary = await CatalogQueries.GetSummaryAsync(ctx);
                Assert.Equal(2, summary.WithUsableCandidate);   // a, b (one.b identical, але two.b usable)
                Assert.Equal(1, summary.WithoutAnyCandidate);   // c
            }

            await RunAsync(db, root, "broken");

            using (LocalizationDbContext ctx = db.CreateContext())
            {
                Assert.Equal(4, ctx.Repositories.Count());
                Assert.Equal(8, ctx.RepositoryScans.Count());
                Assert.Equal(3, ctx.LocalizationEntries.Count());
                Assert.Equal(3, ctx.EntrySourceRevisions.Count());
                Assert.Equal(4, ctx.ServerTranslationCandidates.Count());
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Prototype_yaml_keys_import_from_main_and_foreign_yaml_as_candidates()
    {
        string root = Path.Combine(Path.GetTempPath(), "ss14loc-bridge-yaml-" + Guid.NewGuid().ToString("N"));
        try
        {
            Write(root, "main", "other = Other\nseeds-holymelon-name = holymelon\n");
            Write(root, "one", "other = Інше\n");
            string mainPrototypes = Path.Combine(root, "main", "prototypes");
            string onePrototypes = Path.Combine(root, "one", "prototypes");
            Directory.CreateDirectory(mainPrototypes);
            Directory.CreateDirectory(onePrototypes);
            File.WriteAllText(Path.Combine(mainPrototypes, "p.yml"), """
                - type: entity
                  id: Wirecutter
                  name: wirecutter
                  description: This kills the wire.
                - type: seed
                  id: holymelon
                  name: seeds-holymelon-name
                  displayName: seeds-holymelon-display-name
                - type: seed
                  id: megamelon
                  name: megamelon
                  displayName: megamelon vine
                """);
            File.WriteAllText(Path.Combine(onePrototypes, "p.yml"), """
                - type: entity
                  id: Wirecutter
                  name: кусачки
                  description: Ріже дріт.
                - type: seed
                  id: holymelon
                  name: seeds-holymelon-name
                  displayName: seeds-holymelon-display-name
                - type: seed
                  id: megamelon
                  name: мегакавун
                  displayName: ліана мегакавуна
                """);

            RepositorySource main = Source("main") with { PrototypesPath = "prototypes" };
            RepositorySource one = Source("one") with { PrototypesPath = "prototypes" };
            var config = new RepositoryConfig { Main = main, Sources = new[] { one } };
            using var db = new TestDb();
            using LocalizationDbContext ctx = db.CreateContext();
            var bridge = new ScanImportBridge(ctx);
            var options = new ScanRunOptions { OnSourceScanned = bridge.HandleAsync };

            RepositoryScanReport report = await new RepositoryScanService(new FakeSyncer(root))
                .RunAsync(config, root, options, CancellationToken.None);

            Assert.Equal(ScanStatus.Completed, report.Status);
            using LocalizationDbContext verify = db.CreateContext();
            var keys = verify.LocalizationEntries.Select(e => e.EntryKey).OrderBy(k => k).ToArray();
            Assert.Equal(new[]
            {
                "Message:ent-Wirecutter",
                "Message:other",
                "Message:seeds-holymelon-name",
                "Message:seeds-megamelon-display-name",
                "Message:seeds-megamelon-name",
                "MessageAttribute:ent-Wirecutter:desc",
            }, keys);

            var candidates = verify.ServerTranslationCandidates
                .Include(c => c.Entry)
                .Select(c => new { c.Entry.EntryKey, c.Text })
                .ToList();
            Assert.Contains(candidates, c => c.EntryKey == "Message:ent-Wirecutter" && c.Text == "кусачки");
            Assert.Contains(candidates, c => c.EntryKey == "MessageAttribute:ent-Wirecutter:desc" && c.Text == "Ріже дріт.");
            Assert.Contains(candidates, c => c.EntryKey == "Message:seeds-megamelon-name" && c.Text == "мегакавун");
            Assert.Contains(candidates, c => c.EntryKey == "Message:seeds-megamelon-display-name" && c.Text == "ліана мегакавуна");
            Assert.DoesNotContain(candidates, c => c.EntryKey.StartsWith("Message:seeds-holymelon", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, recursive: true);
            }
        }
    }

    [Fact]
    public void Quality_mapping_covers_every_classification()
    {
        foreach (CandidateClassification classification in Enum.GetValues<CandidateClassification>())
        {
            CandidateQuality quality = ScanImportBridge.MapQuality(classification);
            Assert.Equal(classification.ToString(), quality.ToString());
        }
    }
}
