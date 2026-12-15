using System.Globalization;
using Localization.Core.Models;
using Localization.Database;
using Localization.Database.Entities;
using Localization.Database.Import;
using Localization.RepositoryScanner.Matching;
using Localization.RepositoryScanner.Prototypes;
using Localization.RepositoryScanner.Scanning;

namespace Localization.Cli;

/// <summary>
/// З'єднує результат <see cref="RepositoryScanService"/> із базою даних: реєструє джерело, записує сканування,
/// імпортує англійські записи (головне джерело) або кандидатів (інші джерела). Підключається через
/// <see cref="ScanRunOptions.OnSourceScanned"/>. Використовує один DbContext; імпортери очищають його ChangeTracker.
/// </summary>
public sealed class ScanImportBridge
{
    private readonly LocalizationDbContext _db;
    private bool _mainImported;

    public ScanImportBridge(LocalizationDbContext db)
    {
        _db = db;
    }

    /// <summary>Підсумок по кожному джерелу в порядку обробки (для виводу в консоль).</summary>
    public List<string> Log { get; } = new();

    public async Task HandleAsync(SourceScanArtifact artifact, CancellationToken cancellationToken)
    {
        SourceScanReport report = artifact.Report;
        string label = artifact.IsMain ? "MAIN" : "SOURCE";
        DateTimeOffset now = artifact.FinishedAt.ToUniversalTime();

        var info = new RepositoryInfo(
            artifact.Source.Name,
            artifact.Source.GitUrl,
            artifact.Source.Branch,
            artifact.Source.LocalePath,
            artifact.IsMain ? RepositoryRole.Main : RepositoryRole.TranslationSource,
            artifact.Source.Enabled,
            artifact.Source.Notes);
        int repositoryId = await RepositoryRegistry.EnsureRepositoryAsync(_db, info, now, cancellationToken);
        int scanId = await RepositoryRegistry.RecordScanAsync(
            _db,
            repositoryId,
            new ScanRecord(
                report.Status,
                report.CommitHash,
                report.Error,
                artifact.StartedAt.ToUniversalTime(),
                now,
                report.Statistics),
            cancellationToken);

        if (artifact.Scan is null)
        {
            Log.Add($"[{label}] {report.Name}: scan {report.Status}, nothing imported ({report.Error ?? "no data"})");
            return;
        }

        // Неповний скан (синтаксичні помилки, недоступні файли, зламані YAML-прототипи):
        // відсутність запису ще не означає, що його прибрали з джерела.
        FtlScanStatistics? stats = report.Statistics;
        bool complete = stats is not null && stats.SyntaxErrors == 0 && stats.FilesFailed == 0
            && (report.Prototypes is null || (report.Prototypes.FilesFailed == 0 && report.Prototypes.FailedBlocks == 0
                && report.Prototypes.Error is null));

        if (artifact.IsMain)
        {
            SourceImportSummary summary = await new SourceEntryImporter().ImportAsync(
                _db, scanId, report.CommitHash, artifact.Scan.Entries, complete, now, cancellationToken);
            _mainImported = true;
            Log.Add(
                $"[{label}] {report.Name}: entries added {Num(summary.Added)}, source changed {Num(summary.SourceChanged)}, "
                + $"reactivated {Num(summary.Reactivated)}, moved {Num(summary.Moved)}, unchanged {Num(summary.Unchanged)}, "
                + $"marked not current {Num(summary.MarkedNotCurrent)}"
                + Rejected(stats)
                + PrototypesText(report.Prototypes)
                + (complete ? string.Empty : " (scan incomplete: missing entries were NOT marked)"));
            return;
        }

        if (!_mainImported)
        {
            Log.Add($"[{label}] {report.Name}: candidates skipped (main source was not imported in this run)");
            return;
        }

        if (report.Comparison is null || report.CommitHash is null)
        {
            Log.Add($"[{label}] {report.Name}: candidates skipped (no comparison)");
            return;
        }

        IReadOnlyList<CandidateImportItem> items = BuildItems(artifact.Scan, report.Comparison);
        CandidateImportSummary candidates = await new CandidateImporter().ImportAsync(
            _db, repositoryId, scanId, report.CommitHash, items, complete, now, cancellationToken);
        Log.Add(
            $"[{label}] {report.Name}: candidates added {Num(candidates.Added)}, changed {Num(candidates.Changed)}, "
            + $"unchanged {Num(candidates.Unchanged)}, marked not current {Num(candidates.MarkedNotCurrent)}, "
            + $"skipped (no catalog entry) {Num(candidates.SkippedUnknownEntry)}"
            + Rejected(stats)
            + PrototypesText(report.Prototypes)
            + (complete ? string.Empty : " (scan incomplete: missing candidates were NOT marked)"));
    }

    /// <summary>
    /// Скільки записів джерела не взято через помилки в самих FTL: зламані блоки (синтаксичні помилки)
    /// і повторні ключі (береться перший). Решта записів файла імпортується.
    /// </summary>
    private static string Rejected(FtlScanStatistics? stats)
    {
        if (stats is null || (stats.SyntaxErrors == 0 && stats.DuplicateKeys == 0))
        {
            return string.Empty;
        }

        return $" (rejected: {Num(stats.SyntaxErrors)} broken entries, {Num(stats.DuplicateKeys)} duplicate keys kept first)";
    }

    private static string PrototypesText(PrototypeScanInfo? prototypes)
    {
        if (prototypes is null)
        {
            return string.Empty;
        }

        if (prototypes.Error is not null)
        {
            return $" [prototypes: {prototypes.Error}]";
        }

        return $" [prototypes: {Num(prototypes.Prototypes)} (derived FTL units {Num(prototypes.GeneratedEntries)}, "
            + $"references {Num(prototypes.ReferencedFields)}, already in FTL {Num(prototypes.SkippedExisting)}, "
            + $"unmapped {Num(prototypes.UnmappedFields)})]";
    }

    /// <summary>Перетворює результат зіставлення на елементи імпорту. Класифікація й структурні помилки лишаються тими, що дав сканер.</summary>
    public static IReadOnlyList<CandidateImportItem> BuildItems(FtlScanResult candidateScan, SourceComparison comparison)
    {
        var byKey = new Dictionary<string, FtlEntry>(StringComparer.Ordinal);
        foreach (FtlEntry entry in candidateScan.Entries)
        {
            byKey[entry.EntryKey] = entry;
        }

        var items = new List<CandidateImportItem>(comparison.Matches.Count);
        foreach (CandidateMatch match in comparison.Matches)
        {
            if (!byKey.TryGetValue(match.EntryKey, out FtlEntry? entry))
            {
                continue;
            }

            string? structureErrors = match.Diagnostics.Count == 0
                ? null
                : string.Join("; ", match.Diagnostics.Select(d => $"{d.Code}: {d.Message}"));
            items.Add(new CandidateImportItem(match.EntryKey, entry, MapQuality(match.Classification), structureErrors));
        }

        return items;
    }

    public static CandidateQuality MapQuality(CandidateClassification classification) => classification switch
    {
        CandidateClassification.Usable => CandidateQuality.Usable,
        CandidateClassification.IdenticalToSource => CandidateQuality.IdenticalToSource,
        CandidateClassification.NotTranslated => CandidateQuality.NotTranslated,
        CandidateClassification.StructureErrors => CandidateQuality.StructureErrors,
        _ => throw new ArgumentOutOfRangeException(nameof(classification), classification, "Невідома класифікація кандидата."),
    };

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
