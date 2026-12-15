using Localization.FtlReader.Extraction;
using Localization.FtlReader.Parsing;
using Localization.FtlReader.Source;

namespace Localization.FtlCleaner;

/// <summary>Запис (message/term) з відомими межами у файлі. Рядки 1-based, включно.</summary>
/// <param name="Key">Ключ запису: <c>foo</c> або <c>-term</c> (на рівні запису, не одиниці).</param>
/// <param name="LeadingCommentStartLine">Початок коментаря <c>#</c>, що безпосередньо передує запису; 0, якщо його немає.</param>
internal sealed record AnalyzedEntry(string Key, int StartLine, int EndLine, int LeadingCommentStartLine);

/// <summary>Блок Junk (синтаксична помилка). <see cref="Located"/> = false, якщо межі визначити не вдалося.</summary>
internal sealed record AnalyzedJunk(
    bool Located,
    int StartLine,
    int EndLine,
    int LeadingCommentStartLine,
    int ErrorLine,
    string Kind,
    string Message);

/// <summary>
/// Розбір одного файла тими самими компонентами, що й <c>FtlFileReader</c> (Linguini + вирівнювач),
/// але з межами цілих записів і Junk. Зміни в Reader не вносились: використано лише його публічні типи.
/// </summary>
internal sealed class FileAnalysis
{
    private FileAnalysis(
        string normalizedText,
        SourceDocument document,
        IReadOnlyList<string> allKeys,
        IReadOnlyList<AnalyzedEntry> locatedEntries,
        IReadOnlyList<string> unlocatedKeys,
        IReadOnlyList<AnalyzedJunk> junks)
    {
        NormalizedText = normalizedText;
        Document = document;
        AllKeys = allKeys;
        LocatedEntries = locatedEntries;
        UnlocatedKeys = unlocatedKeys;
        Junks = junks;
    }

    public string NormalizedText { get; }

    public SourceDocument Document { get; }

    /// <summary>Ключі всіх успішно розібраних записів у порядку появи (з урахуванням дублікатів), у тому числі без визначених меж.</summary>
    public IReadOnlyList<string> AllKeys { get; }

    /// <summary>Записи з визначеними межами, у порядку появи у файлі.</summary>
    public IReadOnlyList<AnalyzedEntry> LocatedEntries { get; }

    /// <summary>Ключі записів, межі яких вирівнювач визначити не зміг (FTL003 у Reader).</summary>
    public IReadOnlyList<string> UnlocatedKeys { get; }

    /// <summary>Справжні синтаксичні помилки. Рядки <c>#слово</c> без пробілу (FTL102) сюди НЕ входять.</summary>
    public IReadOnlyList<AnalyzedJunk> Junks { get; }

    public static FileAnalysis Analyze(string relativePath, string text)
    {
        string normalized = TextNormalizer.Normalize(text);
        var doc = new SourceDocument(normalized);
        ParsedFile parsed = LinguiniFileParser.Parse(doc, relativePath);
        IReadOnlyList<SourceBlock> blocks = SourceBlockScanner.Scan(doc);

        // Усі діапазони Junk (разом з FTL102) віддаємо вирівнювачу — так само, як це робить FtlFileReader.
        var junkRanges = parsed.Errors.Select(e => (Start: e.SliceStart, End: e.SliceEnd)).ToList();
        var requests = parsed.Entries
            .Select(e => new AlignmentRequest((e.IsTerm ? "-" : string.Empty) + e.Id, e.Attributes.Select(a => a.Name).ToList()))
            .ToList();
        EntryAlignmentResult alignment = EntryAligner.Align(doc, blocks, requests, junkRanges);

        var allKeys = new List<string>();
        var located = new List<AnalyzedEntry>();
        var unlocated = new List<string>();
        for (int i = 0; i < parsed.Entries.Count; i++)
        {
            ParsedEntry entry = parsed.Entries[i];
            string key = (entry.IsTerm ? "-" : string.Empty) + entry.Id;
            allKeys.Add(key);
            EntryLayout? layout = alignment.Layouts[i];
            if (layout is null)
            {
                unlocated.Add(key);
                continue;
            }

            located.Add(new AnalyzedEntry(key, layout.StartLine, layout.EndLine, layout.LeadingCommentBlock?.StartLine ?? 0));
        }

        var junks = new List<AnalyzedJunk>();
        foreach (ParsedSyntaxError error in parsed.Errors)
        {
            if (error.IsMalformedComment)
            {
                continue;
            }

            int errorLine = error.Offset >= 0 && doc.LineCount > 0 ? doc.GetLineNumber(error.Offset) : 1;
            if (error.SliceStart < 0 || error.SliceEnd <= error.SliceStart || doc.LineCount == 0)
            {
                junks.Add(new AnalyzedJunk(false, 0, 0, 0, errorLine, error.Kind, error.Message));
                continue;
            }

            int start = doc.GetLineNumber(error.SliceStart);
            int lastOffset = Math.Min(error.SliceEnd, doc.Text.Length) - 1;
            int end = doc.GetLineNumber(Math.Max(error.SliceStart, lastOffset));
            while (start < end && doc.IsBlank(start))
            {
                start++;
            }

            while (end > start && doc.IsBlank(end))
            {
                end--;
            }

            int leading = 0;
            foreach (SourceBlock block in blocks)
            {
                if (block.Kind == SourceBlockKind.Comment && block.CommentLevel == 1 && block.EndLine + 1 == start)
                {
                    leading = block.StartLine;
                    break;
                }
            }

            junks.Add(new AnalyzedJunk(true, start, end, leading, errorLine, error.Kind, error.Message));
        }

        return new FileAnalysis(normalized, doc, allKeys, located, unlocated, junks);
    }
}
