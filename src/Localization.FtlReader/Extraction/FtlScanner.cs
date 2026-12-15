using System.Text;
using Localization.Core.Enums;
using Localization.Core.Models;

namespace Localization.FtlReader.Extraction;

public sealed record FtlScanOptions
{
    /// <summary>Якщо задано, скануються лише ці відносні шляхи (повторний запуск проблемних файлів).</summary>
    public IReadOnlyCollection<string>? OnlyFiles { get; init; }
}

/// <summary>
/// Сканує директорію (рекурсивно) або один файл. Помилка в одному файлі не зупиняє решту.
/// Порядок детермінований: файли за ordinal-сортуванням відносного шляху, далі порядок у файлі.
/// </summary>
public sealed class FtlScanner
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly FtlFileReader _reader;

    public FtlScanner(FtlFileReader? reader = null)
    {
        _reader = reader ?? new FtlFileReader();
    }

    public FtlScanResult Scan(string path, FtlScanOptions? options = null)
    {
        var diagnostics = new List<FtlDiagnostic>();
        List<(string Relative, string Full)> files;
        try
        {
            if (File.Exists(path))
            {
                string full = Path.GetFullPath(path);
                files = new List<(string, string)> { (Path.GetFileName(full), full) };
            }
            else if (Directory.Exists(path))
            {
                string root = Path.GetFullPath(path);
                files = Directory.EnumerateFiles(root, "*.ftl", SearchOption.AllDirectories)
                    .Select(f => (Relative: Path.GetRelativePath(root, f).Replace('\\', '/'), Full: f))
                    .OrderBy(f => f.Relative, StringComparer.Ordinal)
                    .ToList();
            }
            else
            {
                return FailedScan(path, new FtlDiagnostic(
                    DiagnosticSeverity.Error, FtlDiagnosticCodes.RootNotFound, $"Шлях не існує: {path}"));
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            return FailedScan(path, new FtlDiagnostic(
                DiagnosticSeverity.Error, FtlDiagnosticCodes.FileReadFailed, $"Не вдалося перелічити файли: {ex.Message}"));
        }

        if (options?.OnlyFiles is { } only)
        {
            var wanted = new HashSet<string>(only.Select(f => f.Replace('\\', '/')), StringComparer.Ordinal);
            files = files.Where(f => wanted.Contains(f.Relative)).ToList();
        }

        var fileResults = new List<FtlFileResult>();
        var entries = new List<FtlEntry>();
        var duplicates = new List<FtlEntry>();
        var functionUsage = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var seen = new Dictionary<string, FtlEntry>(StringComparer.Ordinal);
        int compatEntries = 0;
        int malformedComments = 0;
        var errorKinds = new SortedDictionary<string, int>(StringComparer.Ordinal);

        foreach ((string relative, string full) in files)
        {
            FtlFileReadResult read = ReadOne(relative, full);
            fileResults.Add(read.File);
            diagnostics.AddRange(read.Diagnostics);
            compatEntries += read.CompatEntryCount;
            malformedComments += read.MalformedCommentCount;
            if (read.SyntaxErrorKinds is not null)
            {
                foreach (KeyValuePair<string, int> kind in read.SyntaxErrorKinds)
                {
                    errorKinds[kind.Key] = errorKinds.TryGetValue(kind.Key, out int kindTotal) ? kindTotal + kind.Value : kind.Value;
                }
            }

            foreach (KeyValuePair<string, int> usage in read.FunctionUsage)
            {
                functionUsage[usage.Key] = functionUsage.TryGetValue(usage.Key, out int total) ? total + usage.Value : usage.Value;
            }

            foreach (FtlEntry entry in read.Entries)
            {
                if (seen.TryGetValue(entry.EntryKey, out FtlEntry? first))
                {
                    duplicates.Add(entry);
                    diagnostics.Add(new FtlDiagnostic(
                        DiagnosticSeverity.Error,
                        FtlDiagnosticCodes.DuplicateEntryKey,
                        $"Ключ '{entry.EntryKey}' уже визначено в {first.RelativeFilePath}:{first.StartLine}. Перший запис збережено, цей відхилено.",
                        entry.RelativeFilePath,
                        entry.StartLine > 0 ? entry.StartLine : null,
                        null,
                        entry.EntryKey));
                }
                else
                {
                    seen[entry.EntryKey] = entry;
                    entries.Add(entry);
                }
            }
        }

        FtlScanStatistics statistics = BuildStatistics(fileResults, entries, duplicates.Count, diagnostics, compatEntries, malformedComments, errorKinds);
        bool hasErrors = fileResults.Any(f => f.Status != FtlFileStatus.Parsed)
            || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

        return new FtlScanResult(
            path,
            hasErrors ? ScanStatus.CompletedWithErrors : ScanStatus.Completed,
            fileResults,
            entries,
            duplicates,
            diagnostics,
            statistics,
            functionUsage);
    }

    private FtlFileReadResult ReadOne(string relative, string full)
    {
        string text;
        try
        {
            text = StrictUtf8.GetString(File.ReadAllBytes(full));
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
        {
            return FtlFileReader.Failed(relative, string.Empty, new FtlDiagnostic(
                DiagnosticSeverity.Error,
                FtlDiagnosticCodes.FileReadFailed,
                $"Не вдалося прочитати файл як UTF-8: {ex.Message}",
                relative));
        }

        return _reader.Read(relative, text);
    }

    private static FtlScanStatistics BuildStatistics(
        List<FtlFileResult> files,
        List<FtlEntry> entries,
        int duplicateCount,
        List<FtlDiagnostic> diagnostics,
        int compatEntries,
        int malformedComments,
        IReadOnlyDictionary<string, int> errorKinds) =>
        new()
        {
            FilesScanned = files.Count(f => f.Status != FtlFileStatus.Failed),
            FilesWithSyntaxErrors = files.Count(f => f.Status == FtlFileStatus.ParsedWithErrors),
            FilesFailed = files.Count(f => f.Status == FtlFileStatus.Failed),
            MessageUnits = entries.Count(e => e.EntryKind == EntryKind.Message),
            TermUnits = entries.Count(e => e.EntryKind == EntryKind.Term),
            MessageAttributeUnits = entries.Count(e => e.EntryKind == EntryKind.MessageAttribute),
            TermAttributeUnits = entries.Count(e => e.EntryKind == EntryKind.TermAttribute),
            MultilineUnits = entries.Count(e => e.Tags.Contains(EntryTags.Multiline)),
            VariableUsages = entries.Sum(e => e.StructureSignature.Variables.Count),
            SelectorUsages = entries.Sum(e => e.StructureSignature.SelectorCount),
            SyntaxErrors = files.Sum(f => f.SyntaxErrorCount),
            SyntaxErrorsByKind = new Dictionary<string, int>(errorKinds),
            MalformedComments = malformedComments,
            Ss14CompatEntries = compatEntries,
            DuplicateKeys = duplicateCount,
            Warnings = diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning),
        };

    private static FtlScanResult FailedScan(string path, FtlDiagnostic diagnostic) =>
        new(
            path,
            ScanStatus.Failed,
            Array.Empty<FtlFileResult>(),
            Array.Empty<FtlEntry>(),
            Array.Empty<FtlEntry>(),
            new[] { diagnostic },
            new FtlScanStatistics(),
            new Dictionary<string, int>());
}
