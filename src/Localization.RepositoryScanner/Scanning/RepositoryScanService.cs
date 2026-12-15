using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Git;
using Localization.RepositoryScanner.Matching;
using Localization.RepositoryScanner.Prototypes;

namespace Localization.RepositoryScanner.Scanning;

public sealed record ScanRunOptions
{
    /// <summary>Якщо задано, обробляються лише ці джерела (головне англійське джерело скануються завжди).</summary>
    public IReadOnlyCollection<string>? OnlySources { get; init; }

    /// <summary>
    /// Викликається після обробки кожного джерела (спершу головного), навіть якщо воно не вдалося (тоді <c>Scan == null</c>).
    /// Дозволяє зберегти результат у БД, не тримаючи всі записи в звіті. Виняток із обробника перериває запуск.
    /// </summary>
    public Func<SourceScanArtifact, CancellationToken, Task>? OnSourceScanned { get; init; }
}

/// <summary>Повний результат обробки одного джерела: звіт плюс прочитані записи (у звіт для JSON вони не потрапляють).</summary>
/// <param name="English">Результат головного джерела; null для самого головного й коли воно не вдалося.</param>
public sealed record SourceScanArtifact(
    RepositorySource Source,
    bool IsMain,
    SourceScanReport Report,
    FtlScanResult? Scan,
    FtlScanResult? English,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt);

public sealed record SourceScanReport(
    string Name,
    string GitUrl,
    string Branch,
    string LocalePath,
    string? CommitHash,
    ScanStatus Status,
    string? Error,
    FtlScanStatistics? Statistics,
    SourceComparison? Comparison,
    PrototypeScanInfo? Prototypes = null);

public sealed record RepositoryScanReport(
    DateTimeOffset StartedAtUtc,
    ScanStatus Status,
    SourceScanReport Main,
    IReadOnlyList<SourceScanReport> Sources,
    CandidateCoverage? Coverage = null);

/// <summary>
/// Режим «Compare only»: синхронізує джерела, читає FTL і порівнює з головним en-US.
/// Якщо в джерелі задано <see cref="RepositorySource.PrototypesPath"/>, YAML-прототипи перетворюються на
/// стандартні FTL-ключі: для головного джерела вони доповнюють каталог, для решти — стають кандидатами.
/// База даних не змінюється (її ще немає). Збій одного джерела не зупиняє решту.
/// </summary>
public sealed class RepositoryScanService
{
    private readonly IRepositorySyncer _syncer;
    private readonly FtlScanner _scanner;
    private readonly PrototypeScanner _prototypeScanner;
    private readonly PrototypeFtlConverter _prototypeConverter;

    public RepositoryScanService(
        IRepositorySyncer syncer,
        FtlScanner? scanner = null,
        PrototypeScanner? prototypeScanner = null,
        PrototypeFtlConverter? prototypeConverter = null)
    {
        _syncer = syncer;
        _scanner = scanner ?? new FtlScanner();
        _prototypeScanner = prototypeScanner ?? new PrototypeScanner();
        _prototypeConverter = prototypeConverter ?? new PrototypeFtlConverter();
    }

    public async Task<RepositoryScanReport> RunAsync(
        RepositoryConfig config,
        string workDirectory,
        ScanRunOptions? options,
        CancellationToken cancellationToken)
    {
        DateTimeOffset started = DateTimeOffset.UtcNow;

        (SourceScanReport mainReport, FtlScanResult? english) = await ScanMainAsync(config.Main, workDirectory, cancellationToken);
        await NotifyAsync(options, new SourceScanArtifact(config.Main, true, mainReport, english, null, started, DateTimeOffset.UtcNow), cancellationToken);
        var reports = new List<SourceScanReport>();
        if (english is null)
        {
            return new RepositoryScanReport(started, ScanStatus.Failed, mainReport, reports);
        }

        HashSet<string>? only = options?.OnlySources is { Count: > 0 } names
            ? new HashSet<string>(names, StringComparer.OrdinalIgnoreCase)
            : null;

        foreach (RepositorySource source in config.Sources)
        {
            if (!source.Enabled || (only is not null && !only.Contains(source.Name)))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            DateTimeOffset sourceStarted = DateTimeOffset.UtcNow;
            (SourceScanReport sourceReport, FtlScanResult? sourceScan) = await ScanSourceAsync(source, english, workDirectory, cancellationToken);
            reports.Add(sourceReport);
            await NotifyAsync(options, new SourceScanArtifact(source, false, sourceReport, sourceScan, english, sourceStarted, DateTimeOffset.UtcNow), cancellationToken);
        }

        bool anyProblem = mainReport.Status != ScanStatus.Completed
            || reports.Any(r => r.Status != ScanStatus.Completed);
        CandidateCoverage coverage = CandidateCoverageCalculator.Calculate(
            english.Entries.Count,
            reports.Where(r => r.Comparison is not null).Select(r => (r.Name, r.Comparison!)).ToList());
        return new RepositoryScanReport(
            started,
            anyProblem ? ScanStatus.CompletedWithErrors : ScanStatus.Completed,
            mainReport,
            reports,
            coverage);
    }

    private async Task<(SourceScanReport, FtlScanResult?)> ScanMainAsync(
        RepositorySource main, string workDirectory, CancellationToken cancellationToken)
    {
        (SourceScanReport report, FtlScanResult? scan) = await SyncAndScanAsync(main, workDirectory, cancellationToken);
        // Головне джерело без жодного запису не може бути основою каталогу.
        if (scan is null || scan.Status == ScanStatus.Failed || scan.Entries.Count == 0)
        {
            SourceScanReport failed = report with
            {
                Status = ScanStatus.Failed,
                Error = report.Error ?? "Головне англійське джерело не дало жодного запису.",
            };
            return (failed, null);
        }

        return (report, scan);
    }

    private static Task NotifyAsync(ScanRunOptions? options, SourceScanArtifact artifact, CancellationToken cancellationToken) =>
        options?.OnSourceScanned is { } callback ? callback(artifact, cancellationToken) : Task.CompletedTask;

    private async Task<(SourceScanReport, FtlScanResult?)> ScanSourceAsync(
        RepositorySource source, FtlScanResult english, string workDirectory, CancellationToken cancellationToken)
    {
        (SourceScanReport report, FtlScanResult? scan) = await SyncAndScanAsync(source, workDirectory, cancellationToken);
        if (scan is null || scan.Status == ScanStatus.Failed)
        {
            return (report, null);
        }

        return (report with { Comparison = TranslationMatcher.Compare(english, scan) }, scan);
    }

    private async Task<(SourceScanReport, FtlScanResult?)> SyncAndScanAsync(
        RepositorySource source, string workDirectory, CancellationToken cancellationToken)
    {
        SourceScanReport Base(
            ScanStatus status, string? commit, string? error, FtlScanStatistics? stats, PrototypeScanInfo? prototypes) =>
            new(source.Name, source.GitUrl, source.Branch, source.LocalePath, commit, status, error, stats, null, prototypes);

        RepositorySyncResult sync;
        try
        {
            sync = await _syncer.SyncAsync(source, workDirectory, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (Base(ScanStatus.Failed, null, "Синхронізація не вдалася: " + ex.Message, null, null), null);
        }

        string localeDirectory = Path.Combine(sync.CheckoutPath, source.LocalePath.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(localeDirectory))
        {
            return (Base(ScanStatus.Failed, sync.CommitHash, $"Шлях локалі не знайдено в репозиторії: {source.LocalePath}", null, null), null);
        }

        FtlScanResult scan = _scanner.Scan(localeDirectory);
        (scan, PrototypeScanInfo? prototypeInfo) = ApplyPrototypes(source, sync.CheckoutPath, scan);
        // Сканування з синтаксичними помилками не видається за повністю успішне.
        return (Base(scan.Status, sync.CommitHash, null, scan.Statistics, prototypeInfo), scan);
    }

    /// <summary>
    /// Додає до FTL-скану одиниці з YAML-прототипів (якщо в джерелі задано PrototypesPath).
    /// Наявні FTL-ключі мають приоритет: згенерований ключ не перекриває запис із .ftl.
    /// </summary>
    private (FtlScanResult Scan, PrototypeScanInfo? Info) ApplyPrototypes(
        RepositorySource source, string checkoutPath, FtlScanResult scan)
    {
        if (string.IsNullOrWhiteSpace(source.PrototypesPath))
        {
            return (scan, null);
        }

        string relative = source.PrototypesPath.Replace('\\', '/').Trim('/');
        string directory = Path.Combine(checkoutPath, relative.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(directory))
        {
            string error = $"Каталог прототипів не знайдено в репозиторії: {relative}";
            var info = new PrototypeScanInfo(relative, 0, 0, 0, 0, 0, 0, 0, 0, 0, error);
            FtlScanResult withError = scan.Status == ScanStatus.Failed
                ? scan
                : scan with { Status = ScanStatus.CompletedWithErrors };
            return (withError, info);
        }

        PrototypeScanResult prototypeScan = _prototypeScanner.Scan(directory);
        KnownFluentKeys known = KnownFluentKeys.FromEntries(scan.Entries);
        PrototypeConversionResult conversion = _prototypeConverter.Convert(prototypeScan, known, relative);
        IReadOnlyList<FtlEntry> derived = conversion.Entries;

        if (derived.Count > 0)
        {
            var seen = new HashSet<string>(scan.Entries.Select(e => e.EntryKey), StringComparer.Ordinal);
            var entries = new List<FtlEntry>(scan.Entries.Count + derived.Count);
            entries.AddRange(scan.Entries);
            var duplicates = scan.DuplicateEntries.ToList();
            foreach (FtlEntry entry in derived)
            {
                if (seen.Add(entry.EntryKey))
                {
                    entries.Add(entry);
                }
                else
                {
                    duplicates.Add(entry);
                }
            }

            FtlScanStatistics stats = scan.Statistics with
            {
                MessageUnits = scan.Statistics.MessageUnits + derived.Count(e => e.EntryKind == EntryKind.Message),
                TermUnits = scan.Statistics.TermUnits + derived.Count(e => e.EntryKind == EntryKind.Term),
                MessageAttributeUnits = scan.Statistics.MessageAttributeUnits + derived.Count(e => e.EntryKind == EntryKind.MessageAttribute),
                TermAttributeUnits = scan.Statistics.TermAttributeUnits + derived.Count(e => e.EntryKind == EntryKind.TermAttribute),
                PrototypeDerivedUnits = derived.Count,
                PrototypeFilesFailed = prototypeScan.FilesFailed,
                PrototypeFailedBlocks = conversion.Summary.FailedBlocks,
            };
            scan = scan with { Entries = entries, DuplicateEntries = duplicates, Statistics = stats };
        }
        else
        {
            scan = scan with
            {
                Statistics = scan.Statistics with
                {
                    PrototypeDerivedUnits = 0,
                    PrototypeFilesFailed = prototypeScan.FilesFailed,
                    PrototypeFailedBlocks = conversion.Summary.FailedBlocks,
                },
            };
        }

        bool problems = prototypeScan.FilesFailed > 0 || conversion.Summary.FailedBlocks > 0;
        if (problems && scan.Status == ScanStatus.Completed)
        {
            scan = scan with { Status = ScanStatus.CompletedWithErrors };
        }

        string? prototypeError = problems
            ? $"Помилок у YAML-прототипах: файлів {prototypeScan.FilesFailed}, блоків {conversion.Summary.FailedBlocks}."
            : null;
        var prototypeInfo = new PrototypeScanInfo(
            relative,
            prototypeScan.FilesScanned,
            prototypeScan.FilesFailed,
            prototypeScan.Prototypes.Count,
            conversion.Summary.LiteralFields,
            conversion.Summary.ReferencedFields,
            derived.Count,
            conversion.Summary.SkippedExisting,
            conversion.Summary.UnmappedFields,
            conversion.Summary.FailedBlocks,
            prototypeError);
        return (scan, prototypeInfo);
    }
}
