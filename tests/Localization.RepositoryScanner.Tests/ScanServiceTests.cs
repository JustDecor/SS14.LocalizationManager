using Localization.Core.Enums;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Scanning;

namespace Localization.RepositoryScanner.Tests;

public sealed class ScanServiceTests
{
    private static RepositorySource Src(string name) => new()
    {
        Name = name,
        GitUrl = "https://example.com/" + name + ".git",
        Branch = "master",
        LocalePath = "loc",
    };

    private static RepositoryConfig Config(params string[] sources) => new()
    {
        Main = Src("main-en"),
        Sources = sources.Select(Src).ToList(),
    };

    private static void Seed(TempRepos repos)
    {
        repos.AddLocale("main-en", "loc", "a.ftl", "a = Hello\nb = World\n");
        repos.AddLocale("one", "loc", "a.ftl", "a = Привіт\nzzz = Зайве\n");
        repos.AddLocale("two", "loc", "a.ftl", "a = Привіт\nb = Світ\n");
    }

    [Fact]
    public async Task Compares_every_source_with_main()
    {
        using var repos = new TempRepos();
        Seed(repos);
        var service = new RepositoryScanService(new FakeSyncer(repos.Root));

        RepositoryScanReport report = await service.RunAsync(Config("one", "two"), repos.Root, null, CancellationToken.None);

        Assert.Equal(ScanStatus.Completed, report.Status);
        Assert.Equal("commit-main-en", report.Main.CommitHash);
        Assert.Equal(2, report.Sources.Count);
        Assert.Equal(1, report.Sources[0].Comparison!.Matched);
        Assert.Equal(1, report.Sources[0].Comparison!.ExternalOnly);
        Assert.Equal(1, report.Sources[0].Comparison!.MissingInCandidate);
        Assert.Equal(2, report.Sources[1].Comparison!.Usable);
    }

    [Fact]
    public async Task Failing_source_does_not_stop_others_and_is_not_reported_as_success()
    {
        using var repos = new TempRepos();
        Seed(repos);
        var service = new RepositoryScanService(new FakeSyncer(repos.Root, "one"));

        RepositoryScanReport report = await service.RunAsync(Config("one", "two"), repos.Root, null, CancellationToken.None);

        Assert.Equal(ScanStatus.CompletedWithErrors, report.Status);
        Assert.Equal(ScanStatus.Failed, report.Sources[0].Status);
        Assert.Contains("мережа недоступна", report.Sources[0].Error);
        Assert.Null(report.Sources[0].Comparison);
        Assert.Equal(ScanStatus.Completed, report.Sources[1].Status);
        Assert.NotNull(report.Sources[1].Comparison);
    }

    [Fact]
    public async Task Main_failure_fails_whole_run_and_skips_sources()
    {
        using var repos = new TempRepos();
        Seed(repos);
        var syncer = new FakeSyncer(repos.Root, "main-en");
        var service = new RepositoryScanService(syncer);

        RepositoryScanReport report = await service.RunAsync(Config("one"), repos.Root, null, CancellationToken.None);

        Assert.Equal(ScanStatus.Failed, report.Status);
        Assert.Empty(report.Sources);
        Assert.Equal(new[] { "main-en" }, syncer.Synced);
    }

    [Fact]
    public async Task Missing_locale_path_is_reported_as_failed_source()
    {
        using var repos = new TempRepos();
        Seed(repos);
        Directory.CreateDirectory(Path.Combine(repos.Root, "empty"));
        var service = new RepositoryScanService(new FakeSyncer(repos.Root));

        RepositoryScanReport report = await service.RunAsync(Config("empty"), repos.Root, null, CancellationToken.None);

        Assert.Equal(ScanStatus.CompletedWithErrors, report.Status);
        Assert.Contains("Шлях локалі не знайдено", report.Sources[0].Error);
    }

    [Fact]
    public async Task Disabled_and_unselected_sources_are_skipped()
    {
        using var repos = new TempRepos();
        Seed(repos);
        RepositoryConfig config = Config("one", "two");
        config = config with { Sources = new[] { config.Sources[0] with { Enabled = false }, config.Sources[1] } };
        var syncer = new FakeSyncer(repos.Root);
        var service = new RepositoryScanService(syncer);

        RepositoryScanReport report = await service.RunAsync(config, repos.Root, new ScanRunOptions { OnlySources = new[] { "TWO" } }, CancellationToken.None);

        Assert.Single(report.Sources);
        Assert.Equal("two", report.Sources[0].Name);
        Assert.Equal(new[] { "main-en", "two" }, syncer.Synced);
    }
}
