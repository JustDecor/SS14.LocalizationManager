using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Matching;
using Localization.RepositoryScanner.Scanning;

namespace Localization.RepositoryScanner.Tests;

public sealed class CoverageTests
{
    private static SourceComparison Comparison(params (string Key, CandidateClassification Class)[] matches) =>
        new(
            SourceUnits: 10,
            CandidateUnits: matches.Length,
            Matched: matches.Length,
            Usable: matches.Count(m => m.Class == CandidateClassification.Usable),
            IdenticalToSource: 0,
            NotTranslated: 0,
            WithStructureErrors: 0,
            ExternalOnly: 0,
            MissingInCandidate: 0,
            Matches: matches
                .Select(m => new CandidateMatch(m.Key, m.Class, "text", "f.ftl", 1, Array.Empty<FtlDiagnostic>()))
                .ToList(),
            ExternalOnlyKeys: Array.Empty<string>());

    [Fact]
    public void Counts_each_key_once_across_sources()
    {
        var a = Comparison(("k1", CandidateClassification.Usable), ("k2", CandidateClassification.Usable), ("k3", CandidateClassification.IdenticalToSource));
        var b = Comparison(("k2", CandidateClassification.Usable), ("k3", CandidateClassification.Usable), ("k4", CandidateClassification.NotTranslated));
        var c = Comparison(("k2", CandidateClassification.Usable), ("k5", CandidateClassification.StructureErrors));

        CandidateCoverage coverage = CandidateCoverageCalculator.Calculate(10, new[] { ("A", a), ("B", b), ("C", c) });

        Assert.Equal(10, coverage.MainUnits);
        Assert.Equal(3, coverage.WithUsableCandidate);      // k1, k2, k3
        Assert.Equal(7, coverage.WithoutUsableCandidate);
        Assert.Equal(5, coverage.WithAnyMatch);             // k1..k5
        Assert.Equal(2, coverage.UsableBySourceCount[1]);   // k1 (A), k3 (B)
        Assert.Equal(1, coverage.UsableBySourceCount[3]);   // k2
        Assert.False(coverage.UsableBySourceCount.ContainsKey(2));
        Assert.Equal(1, coverage.UniqueUsablePerSource["A"]);
        Assert.Equal(1, coverage.UniqueUsablePerSource["B"]);
        Assert.Equal(0, coverage.UniqueUsablePerSource["C"]);
    }

    [Fact]
    public void No_sources_gives_empty_coverage()
    {
        CandidateCoverage coverage = CandidateCoverageCalculator.Calculate(5, Array.Empty<(string, SourceComparison)>());

        Assert.Equal(0, coverage.WithUsableCandidate);
        Assert.Equal(5, coverage.WithoutUsableCandidate);
        Assert.Equal(0, coverage.WithAnyMatch);
        Assert.Empty(coverage.UsableBySourceCount);
        Assert.Empty(coverage.UniqueUsablePerSource);
    }

    [Fact]
    public async Task Service_report_contains_coverage_of_successful_sources_only()
    {
        using var repos = new TempRepos();
        repos.AddLocale("main-en", "loc", "a.ftl", "a = Hello\nb = World\nc = Third\n");
        repos.AddLocale("one", "loc", "a.ftl", "a = Привіт\nzzz = Зайве\n");
        repos.AddLocale("two", "loc", "a.ftl", "a = Привіт\nb = Світ\n");
        var config = new RepositoryConfig
        {
            Main = Source("main-en"),
            Sources = new[] { Source("one"), Source("two"), Source("broken") },
        };
        var service = new RepositoryScanService(new FakeSyncer(repos.Root, "broken"));

        RepositoryScanReport report = await service.RunAsync(config, repos.Root, null, CancellationToken.None);

        CandidateCoverage coverage = report.Coverage!;
        Assert.Equal(3, coverage.MainUnits);
        Assert.Equal(2, coverage.WithUsableCandidate);          // a, b
        Assert.Equal(1, coverage.WithoutUsableCandidate);       // c
        Assert.Equal(1, coverage.UsableBySourceCount[1]);       // b (two)
        Assert.Equal(1, coverage.UsableBySourceCount[2]);       // a (one, two)
        Assert.Equal(0, coverage.UniqueUsablePerSource["one"]);
        Assert.Equal(1, coverage.UniqueUsablePerSource["two"]);
        Assert.False(coverage.UniqueUsablePerSource.ContainsKey("broken"));
    }

    [Fact]
    public async Task Malformed_hash_lines_do_not_make_a_source_completed_with_errors()
    {
        using var repos = new TempRepos();
        repos.AddLocale("main-en", "loc", "a.ftl", "a = Hello\nb = World\n");
        repos.AddLocale("hashy", "loc", "a.ftl", "a = Привіт\n#b = Світ\n");
        var config = new RepositoryConfig { Main = Source("main-en"), Sources = new[] { Source("hashy") } };
        var service = new RepositoryScanService(new FakeSyncer(repos.Root));

        RepositoryScanReport report = await service.RunAsync(config, repos.Root, null, CancellationToken.None);

        Assert.Equal(ScanStatus.Completed, report.Status);
        SourceScanReport hashy = report.Sources.Single();
        Assert.Equal(ScanStatus.Completed, hashy.Status);
        Assert.Equal(0, hashy.Statistics!.SyntaxErrors);
        Assert.Equal(1, hashy.Statistics.MalformedComments);
        Assert.Equal(1, hashy.Comparison!.Matched);
    }

    private static RepositorySource Source(string name) => new()
    {
        Name = name,
        GitUrl = "https://example.com/" + name + ".git",
        Branch = "master",
        LocalePath = "loc",
    };
}
