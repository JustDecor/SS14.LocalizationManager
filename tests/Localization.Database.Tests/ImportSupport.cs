using System.Text;
using Localization.Cli;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.Database.Entities;
using Localization.Database.Import;
using Localization.FtlReader.Extraction;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Git;
using Localization.RepositoryScanner.Matching;

namespace Localization.Database.Tests;

/// <summary>Читає FTL-текст справжнім Reader-ом (через тимчасовий каталог), щоб тести працювали з реальними FtlEntry.</summary>
internal static class FtlSample
{
    public static FtlScanResult Scan(params (string FileName, string Content)[] files)
    {
        string directory = Path.Combine(Path.GetTempPath(), "ss14loc-db-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            foreach ((string fileName, string content) in files)
            {
                File.WriteAllText(Path.Combine(directory, fileName), content.Replace("\r\n", "\n"), new UTF8Encoding(false));
            }

            return new FtlScanner().Scan(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

internal static class ImportHelpers
{
    public static async Task<(int RepositoryId, int ScanId)> NewScanAsync(
        LocalizationDbContext db, string repositoryName, RepositoryRole role, string commit)
    {
        int repositoryId = await RepositoryRegistry.EnsureRepositoryAsync(
            db,
            new RepositoryInfo(repositoryName, "https://example.com/" + repositoryName + ".git", "master", "loc", role),
            TestDb.Now);
        int scanId = await RepositoryRegistry.RecordScanAsync(
            db, repositoryId, new ScanRecord(ScanStatus.Completed, commit, null, TestDb.Now, TestDb.Now, null));
        return (repositoryId, scanId);
    }

    public static async Task<SourceImportSummary> ImportMainAsync(
        TestDb testDb, FtlScanResult english, bool markMissing = true, string commit = "main-commit")
    {
        using LocalizationDbContext db = testDb.CreateContext();
        (_, int scanId) = await NewScanAsync(db, "main", RepositoryRole.Main, commit);
        return await new SourceEntryImporter().ImportAsync(db, scanId, commit, english.Entries, markMissing, TestDb.Now);
    }

    public static async Task<CandidateImportSummary> ImportCandidatesAsync(
        TestDb testDb,
        string repositoryName,
        FtlScanResult english,
        FtlScanResult candidate,
        bool markMissing = true,
        string commit = "src-commit")
    {
        using LocalizationDbContext db = testDb.CreateContext();
        (int repositoryId, int scanId) = await NewScanAsync(db, repositoryName, RepositoryRole.TranslationSource, commit);
        IReadOnlyList<CandidateImportItem> items = ScanImportBridge.BuildItems(candidate, TranslationMatcher.Compare(english, candidate));
        return await new CandidateImporter().ImportAsync(db, repositoryId, scanId, commit, items, markMissing, TestDb.Now);
    }
}

/// <summary>Підміна git для наскрізних тестів: повертає підготовлені каталоги, для вказаних назв кидає помилку.</summary>
internal sealed class FakeSyncer : IRepositorySyncer
{
    private readonly string _root;
    private readonly HashSet<string> _failing;

    public FakeSyncer(string root, params string[] failing)
    {
        _root = root;
        _failing = new HashSet<string>(failing, StringComparer.OrdinalIgnoreCase);
    }

    public Task<RepositorySyncResult> SyncAsync(RepositorySource source, string workDirectory, CancellationToken cancellationToken)
    {
        if (_failing.Contains(source.Name))
        {
            throw new GitCommandException("мережа недоступна");
        }

        return Task.FromResult(new RepositorySyncResult(Path.Combine(_root, source.Name), "commit-" + source.Name));
    }
}
