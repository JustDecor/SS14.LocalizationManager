using System.Globalization;
using System.Text;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;
using Localization.FtlReader.Extraction;

namespace Localization.FtlCleaner;

/// <summary>
/// Знаходить у FTL-файлах записи, що спричиняють помилки, і коментує або видаляє їх.
///
/// Гарантії цілісності даних:
///  - за замовчуванням нічого не записується (dry-run);
///  - перед зміною на місці створюється резервна копія кожного файла (якщо не вимкнено);
///  - очищений текст перерозбирається; якщо множина валідних записів змінилась не так, як очікувалось
///    (зникло щось зайве) або синтаксичні помилки лишились, файл НЕ записується (FTLC001);
///  - BOM і стиль переносів рядків (LF/CRLF) зберігаються; запис атомарний (тимчасовий файл + переміщення).
/// </summary>
public sealed class FtlFileCleaner
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public CleanReport Clean(string path, CleanerOptions options)
    {
        ValidateOptions(path, options);

        var diagnostics = new List<FtlDiagnostic>();
        if (!TryEnumerateFiles(path, out string rootDirectory, out List<(string Relative, string Full)> files, out FtlDiagnostic? rootProblem))
        {
            diagnostics.Add(rootProblem!);
            return Failure(path, options, diagnostics);
        }

        Dictionary<string, List<ValidationHit>> validationHits = new(StringComparer.Ordinal);
        bool unmatched = options.Categories.HasFlag(CleanCategories.Unmatched);
        if (options.Categories.HasFlag(CleanCategories.Validation) || unmatched)
        {
            FtlDiagnostic? referenceProblem = CollectValidationHits(path, options.ReferencePath!, validationHits, unmatched);
            if (referenceProblem is not null)
            {
                diagnostics.Add(referenceProblem);
                return Failure(path, options, diagnostics);
            }
        }

        string? backupRoot = null;
        bool inPlace = options.OutputDirectory is null;
        if (options.Apply && inPlace && options.CreateBackup)
        {
            backupRoot = options.BackupDirectory ?? DefaultBackupDirectory(path, rootDirectory);
        }

        var fileResults = new List<CleanFileResult>();
        var allBlocks = new List<CleanBlock>();
        var seenKeys = new Dictionary<string, (string File, int Line)>(StringComparer.Ordinal);

        foreach ((string relative, string full) in files)
        {
            fileResults.Add(CleanOne(relative, full, options, validationHits, seenKeys, backupRoot, rootDirectory, allBlocks, diagnostics));
        }

        return new CleanReport(
            path,
            options.Mode,
            options.Categories,
            options.Apply,
            options.OutputDirectory,
            backupRoot,
            false,
            fileResults,
            allBlocks,
            diagnostics);
    }

    private static CleanFileResult CleanOne(
        string relative,
        string full,
        CleanerOptions options,
        Dictionary<string, List<ValidationHit>> validationHits,
        Dictionary<string, (string File, int Line)> seenKeys,
        string? backupRoot,
        string rootDirectory,
        List<CleanBlock> allBlocks,
        List<FtlDiagnostic> diagnostics)
    {
        string rawText;
        byte[] originalBytes;
        try
        {
            originalBytes = File.ReadAllBytes(full);
            rawText = StrictUtf8.GetString(originalBytes);
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is DecoderFallbackException)
        {
            diagnostics.Add(new FtlDiagnostic(
                DiagnosticSeverity.Error,
                FtlDiagnosticCodes.FileReadFailed,
                $"Не вдалося прочитати файл як UTF-8: {ex.Message}",
                relative));
            return new CleanFileResult(relative, CleanFileStatus.Skipped, 0, "не вдалося прочитати файл");
        }

        FileAnalysis before = FileAnalysis.Analyze(relative, rawText);
        var fileBlocks = new List<CleanBlock>();
        var edits = new List<EditBlock>();
        var removedKeys = new List<string>();
        int cleanedJunks = 0;
        int unlocatedSyntax = 0;
        bool syntaxEnabled = options.Categories.HasFlag(CleanCategories.Syntax);

        if (syntaxEnabled)
        {
            foreach (AnalyzedJunk junk in before.Junks)
            {
                var reason = new CleanReason(CleanCategories.Syntax, FtlDiagnosticCodes.SyntaxError, $"{junk.Kind}: {junk.Message}");
                if (!junk.Located)
                {
                    unlocatedSyntax++;
                    diagnostics.Add(new FtlDiagnostic(
                        DiagnosticSeverity.Error,
                        CleanerDiagnosticCodes.BlockBoundsUnknown,
                        $"Синтаксичну помилку ({junk.Kind}) не вдалося прив'язати до блока у файлі: блок не чіпали.",
                        relative,
                        junk.ErrorLine));
                    continue;
                }

                cleanedJunks++;
                fileBlocks.Add(new CleanBlock(relative, junk.StartLine, junk.EndLine, null, new[] { reason }));
                edits.Add(new EditBlock(junk.StartLine, junk.EndLine, junk.LeadingCommentStartLine, new[] { reason }));
            }
        }

        // Ключі записів, які вже зустрілись (у цьому та попередніх файлах). Перший запис лишається завжди.
        var reasonsByEntry = new Dictionary<AnalyzedEntry, List<CleanReason>>();
        foreach (AnalyzedEntry entry in before.LocatedEntries)
        {
            if (seenKeys.TryGetValue(entry.Key, out (string File, int Line) first))
            {
                if (options.Categories.HasFlag(CleanCategories.Duplicates))
                {
                    AddReason(reasonsByEntry, entry, new CleanReason(
                        CleanCategories.Duplicates,
                        FtlDiagnosticCodes.DuplicateEntryKey,
                        $"Ключ '{entry.Key}' уже визначено в {first.File}:{first.Line}. Перший запис збережено, цей прибрано."));
                }
            }
            else
            {
                seenKeys[entry.Key] = (relative, entry.StartLine);
            }
        }

        foreach (string key in before.UnlocatedKeys)
        {
            if (!seenKeys.ContainsKey(key))
            {
                seenKeys[key] = (relative, 0);
            }
            else if (options.Categories.HasFlag(CleanCategories.Duplicates))
            {
                diagnostics.Add(UnknownBounds(relative, $"Ключ '{key}' — дублікат, але межі запису визначити не вдалося: запис не чіпали."));
            }
        }

        if ((options.Categories.HasFlag(CleanCategories.Validation) || options.Categories.HasFlag(CleanCategories.Unmatched))
            && validationHits.TryGetValue(relative, out List<ValidationHit>? hits))
        {
            foreach (ValidationHit hit in hits)
            {
                AnalyzedEntry? owner = before.LocatedEntries.FirstOrDefault(e => hit.Line > 0 && e.StartLine <= hit.Line && hit.Line <= e.EndLine);
                if (owner is null)
                {
                    diagnostics.Add(UnknownBounds(relative, $"Помилка перевірки {hit.Code} для '{hit.EntryKey}': межі запису визначити не вдалося, запис не чіпали.", hit.Line));
                    continue;
                }

                CleanCategories category = hit.Code == FtlDiagnosticCodes.ExternalOnlyEntry
                    ? CleanCategories.Unmatched
                    : CleanCategories.Validation;
                AddReason(reasonsByEntry, owner, new CleanReason(category, hit.Code, hit.Message));
            }
        }

        foreach (KeyValuePair<AnalyzedEntry, List<CleanReason>> pair in reasonsByEntry)
        {
            AnalyzedEntry entry = pair.Key;
            fileBlocks.Add(new CleanBlock(relative, entry.StartLine, entry.EndLine, entry.Key, pair.Value));
            edits.Add(new EditBlock(entry.StartLine, entry.EndLine, entry.LeadingCommentStartLine, pair.Value));
            removedKeys.Add(entry.Key);
        }

        fileBlocks.Sort((a, b) => a.StartLine.CompareTo(b.StartLine));
        allBlocks.AddRange(fileBlocks);

        if (fileBlocks.Count == 0)
        {
            return new CleanFileResult(relative, CleanFileStatus.Clean, 0, null);
        }

        string cleaned = TextEditor.Apply(before.Document, edits, options.Mode);

        string? verificationError = Verify(relative, cleaned, before, removedKeys, syntaxEnabled ? cleanedJunks : 0);
        if (verificationError is not null)
        {
            diagnostics.Add(new FtlDiagnostic(
                DiagnosticSeverity.Error,
                CleanerDiagnosticCodes.VerificationFailed,
                $"Перевірка після очищення не пройшла, файл не змінено: {verificationError}",
                relative));
            return new CleanFileResult(relative, CleanFileStatus.Skipped, fileBlocks.Count, "перевірка після очищення не пройшла");
        }

        if (!options.Apply)
        {
            return new CleanFileResult(relative, CleanFileStatus.WouldChange, fileBlocks.Count, null);
        }

        try
        {
            string finalText = RestoreFormatting(cleaned, rawText);
            bool hasBom = originalBytes.Length >= 3 && originalBytes[0] == 0xEF && originalBytes[1] == 0xBB && originalBytes[2] == 0xBF;
            byte[] outputBytes = EncodeUtf8(finalText, hasBom);

            if (options.OutputDirectory is not null)
            {
                string destination = Path.Combine(Path.GetFullPath(options.OutputDirectory), relative.Replace('/', Path.DirectorySeparatorChar));
                WriteAtomic(destination, outputBytes);
            }
            else
            {
                if (backupRoot is not null)
                {
                    string backupPath = Path.Combine(Path.GetFullPath(backupRoot), relative.Replace('/', Path.DirectorySeparatorChar)) + ".bak";
                    Directory.CreateDirectory(Path.GetDirectoryName(backupPath)!);
                    File.WriteAllBytes(backupPath, originalBytes);
                }

                WriteAtomic(full, outputBytes);
            }
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            diagnostics.Add(new FtlDiagnostic(
                DiagnosticSeverity.Error,
                CleanerDiagnosticCodes.WriteFailed,
                $"Не вдалося створити резервну копію або записати файл, файл не змінено: {ex.Message}",
                relative));
            return new CleanFileResult(relative, CleanFileStatus.Skipped, fileBlocks.Count, "не вдалося записати файл");
        }

        return new CleanFileResult(relative, CleanFileStatus.Written, fileBlocks.Count, null);
    }

    /// <summary>
    /// Перерозбирає очищений текст і порівнює з початковим станом.
    /// Повертає опис проблеми або null, якщо все гаразд.
    /// </summary>
    internal static string? Verify(string relative, string cleaned, FileAnalysis before, List<string> removedKeys, int expectedFixedJunks)
    {
        FileAnalysis after;
        try
        {
            after = FileAnalysis.Analyze(relative, cleaned);
        }
        catch (Exception ex)
        {
            return $"очищений текст не вдалося розібрати ({ex.GetType().Name}: {ex.Message}).";
        }

        List<string> expected = before.AllKeys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        foreach (string removed in removedKeys)
        {
            // Видаляється один екземпляр ключа (для дубліката — другий; множина лишається коректною).
            if (!expected.Remove(removed))
            {
                return $"внутрішня помилка: ключ '{removed}' не знайдено серед розібраних записів.";
            }
        }

        List<string> actual = after.AllKeys.OrderBy(k => k, StringComparer.Ordinal).ToList();
        if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
        {
            List<string> lost = expected.Except(actual, StringComparer.Ordinal).Take(5).ToList();
            List<string> extra = actual.Except(expected, StringComparer.Ordinal).Take(5).ToList();
            return "множина записів після очищення відрізняється від очікуваної"
                + (lost.Count > 0 ? $"; зникли: {string.Join(", ", lost)}" : string.Empty)
                + (extra.Count > 0 ? $"; з'явились: {string.Join(", ", extra)}" : string.Empty)
                + (lost.Count == 0 && extra.Count == 0 ? "; різна кількість повторів ключів" : string.Empty)
                + ".";
        }

        int expectedSyntax = before.Junks.Count - expectedFixedJunks;
        if (after.Junks.Count != expectedSyntax)
        {
            return $"кількість синтаксичних помилок після очищення — {after.Junks.Count}, очікувалось {expectedSyntax}.";
        }

        return null;
    }

    private static void AddReason(Dictionary<AnalyzedEntry, List<CleanReason>> map, AnalyzedEntry entry, CleanReason reason)
    {
        if (!map.TryGetValue(entry, out List<CleanReason>? list))
        {
            list = new List<CleanReason>();
            map[entry] = list;
        }

        // Той самий код і повідомлення двічі не додаємо (одна одиниця може дати однакові діагностики).
        if (!list.Any(r => r.Code == reason.Code && r.Message == reason.Message))
        {
            list.Add(reason);
        }
    }

    private static FtlDiagnostic UnknownBounds(string relative, string message, int? line = null) =>
        new(DiagnosticSeverity.Error, CleanerDiagnosticCodes.BlockBoundsUnknown, message, relative, line);

    /// <summary>Помилки категорії Validation, згруповані за відносним шляхом файла перекладу.</summary>
    private sealed record ValidationHit(string EntryKey, int Line, string Code, string Message);

    private static FtlDiagnostic? CollectValidationHits(
        string translationPath,
        string referencePath,
        Dictionary<string, List<ValidationHit>> hits,
        bool includeUnmatched)
    {
        var scanner = new FtlScanner();
        FtlScanResult source = scanner.Scan(referencePath);
        if (source.Status == ScanStatus.Failed)
        {
            return new FtlDiagnostic(
                DiagnosticSeverity.Error,
                CleanerDiagnosticCodes.ReferenceUnavailable,
                $"Не вдалося прочитати англійський оригінал '{referencePath}' для категорії validation. Нічого не змінено.");
        }

        FtlScanResult translation = scanner.Scan(translationPath);
        var sourceByKey = source.Entries.ToDictionary(e => e.EntryKey, StringComparer.Ordinal);

        void AddHit(FtlEntry entry, string code, string message)
        {
            if (!hits.TryGetValue(entry.RelativeFilePath, out List<ValidationHit>? list))
            {
                list = new List<ValidationHit>();
                hits[entry.RelativeFilePath] = list;
            }

            list.Add(new ValidationHit(entry.EntryKey, entry.StartLine, code, message));
        }

        foreach (FtlEntry entry in translation.Entries)
        {
            if (!sourceByKey.TryGetValue(entry.EntryKey, out FtlEntry? original))
            {
                if (includeUnmatched)
                {
                    AddHit(entry, FtlDiagnosticCodes.ExternalOnlyEntry,
                        $"Ключа '{entry.EntryKey}' немає в англійському оригіналі.");
                }

                continue;
            }

            foreach (FtlDiagnostic diagnostic in StructureValidator.Validate(original, entry))
            {
                if (diagnostic.Severity != DiagnosticSeverity.Error)
                {
                    continue;
                }

                AddHit(entry, diagnostic.Code, diagnostic.Message);
            }
        }

        return null;
    }

    private static bool TryEnumerateFiles(
        string path,
        out string rootDirectory,
        out List<(string Relative, string Full)> files,
        out FtlDiagnostic? problem)
    {
        rootDirectory = string.Empty;
        files = new List<(string, string)>();
        problem = null;
        try
        {
            if (File.Exists(path))
            {
                string full = Path.GetFullPath(path);
                rootDirectory = Path.GetDirectoryName(full) ?? string.Empty;
                files.Add((Path.GetFileName(full), full));
                return true;
            }

            if (Directory.Exists(path))
            {
                string root = Path.GetFullPath(path);
                rootDirectory = root;
                files = Directory.EnumerateFiles(root, "*.ftl", SearchOption.AllDirectories)
                    .Select(f => (Relative: Path.GetRelativePath(root, f).Replace('\\', '/'), Full: f))
                    .OrderBy(f => f.Relative, StringComparer.Ordinal)
                    .ToList();
                return true;
            }

            problem = new FtlDiagnostic(DiagnosticSeverity.Error, FtlDiagnosticCodes.RootNotFound, $"Шлях не існує: {path}");
            return false;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
        {
            problem = new FtlDiagnostic(DiagnosticSeverity.Error, FtlDiagnosticCodes.FileReadFailed, $"Не вдалося перелічити файли: {ex.Message}");
            return false;
        }
    }

    private static void ValidateOptions(string path, CleanerOptions options)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("Шлях не задано.", nameof(path));
        }

        if (options.Categories == CleanCategories.None)
        {
            throw new ArgumentException("Не вибрано жодної категорії очищення.", nameof(options));
        }

        if ((options.Categories.HasFlag(CleanCategories.Validation) || options.Categories.HasFlag(CleanCategories.Unmatched))
            && string.IsNullOrWhiteSpace(options.ReferencePath))
        {
            throw new ArgumentException("Для категорій Validation і Unmatched потрібен ReferencePath (англійський оригінал).", nameof(options));
        }

        if (options.OutputDirectory is not null && Directory.Exists(path))
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            string output = Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.OutputDirectory));
            if (string.Equals(root, output, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("OutputDirectory збігається з каталогом, що чиститься: використовуйте режим на місці (без OutputDirectory).", nameof(options));
            }
        }
    }

    private static CleanReport Failure(string path, CleanerOptions options, List<FtlDiagnostic> diagnostics) =>
        new(path, options.Mode, options.Categories, false, options.OutputDirectory, null, true,
            Array.Empty<CleanFileResult>(), Array.Empty<CleanBlock>(), diagnostics);

    private static string DefaultBackupDirectory(string path, string rootDirectory)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        if (Directory.Exists(path))
        {
            string trimmed = Path.TrimEndingDirectorySeparator(rootDirectory);
            string parent = Path.GetDirectoryName(trimmed) ?? trimmed;
            return Path.Combine(parent, Path.GetFileName(trimmed) + ".ftl-cleaner-backup", stamp);
        }

        return Path.Combine(rootDirectory, ".ftl-cleaner-backup", stamp);
    }

    /// <summary>Повертає очищений текст зі стилем переносів оригіналу: CRLF, якщо у файлі їх більше, ніж «голих» LF.</summary>
    private static string RestoreFormatting(string normalizedCleaned, string originalRaw)
    {
        int crlf = CountOccurrences(originalRaw, "\r\n");
        int lf = CountOccurrences(originalRaw, "\n") - crlf;
        return crlf > lf ? normalizedCleaned.Replace("\n", "\r\n") : normalizedCleaned;
    }

    private static int CountOccurrences(string text, string value)
    {
        int count = 0;
        int index = 0;
        while ((index = text.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }

    private static byte[] EncodeUtf8(string text, bool withBom)
    {
        byte[] body = new UTF8Encoding(false).GetBytes(text);
        if (!withBom)
        {
            return body;
        }

        byte[] result = new byte[body.Length + 3];
        result[0] = 0xEF;
        result[1] = 0xBB;
        result[2] = 0xBF;
        Buffer.BlockCopy(body, 0, result, 3, body.Length);
        return result;
    }

    private static void WriteAtomic(string destination, byte[] content)
    {
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        string temp = Path.Combine(directory, "." + Path.GetFileName(destination) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllBytes(temp, content);
            File.Move(temp, destination, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
