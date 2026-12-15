namespace Localization.FtlReader.Source;

public enum SourceBlockKind
{
    Comment,
    Entry,
}

/// <summary>
/// Кандидатний блок у файлі. Рядки 1-based, включно.
/// Для Entry <paramref name="LeadingToken"/> — початок першого рядка (id, для terms із дефісом); для Comment порожній.
/// </summary>
public sealed record SourceBlock(
    SourceBlockKind Kind,
    int StartLine,
    int EndLine,
    int CommentLevel,
    string LeadingToken,
    int StartOffset);

/// <summary>
/// Грубе лексичне розбиття файла на блоки: коментарі та "записи".
/// Воно НЕ є парсером Fluent і не визначає семантику: кінцеві межі записів уточнює
/// <see cref="EntryAligner"/> за порядком і ідентифікаторами, які повернув справжній парсер.
/// Причина: закривальна дужка placeable може стояти в колонці 0 (реальний випадок у SS14),
/// тож правило "рядок із колонки 0 починає запис" саме по собі хибне.
/// </summary>
public static class SourceBlockScanner
{
    public static IReadOnlyList<SourceBlock> Scan(SourceDocument doc)
    {
        var blocks = new List<SourceBlock>();
        int n = doc.LineCount;
        int i = 1;
        while (i <= n)
        {
            string line = doc.GetLine(i);
            if (SourceDocument.IsBlankText(line))
            {
                i++;
                continue;
            }

            int level = GetCommentLevel(line);
            if (level > 0)
            {
                int j = i + 1;
                while (j <= n && GetCommentLevel(doc.GetLine(j)) == level)
                {
                    j++;
                }

                blocks.Add(new SourceBlock(SourceBlockKind.Comment, i, j - 1, level, string.Empty, doc.GetLineStartOffset(i)));
                i = j;
                continue;
            }

            int k = i + 1;
            while (k <= n && (SourceDocument.IsBlankText(doc.GetLine(k)) || StartsWithWhitespace(doc.GetLine(k))))
            {
                k++;
            }

            int end = k - 1;
            while (end > i && SourceDocument.IsBlankText(doc.GetLine(end)))
            {
                end--;
            }

            blocks.Add(new SourceBlock(SourceBlockKind.Entry, i, end, 0, GetLeadingToken(line), doc.GetLineStartOffset(i)));
            i = k;
        }

        return blocks;
    }

    /// <summary>
    /// Рівень коментаря (1–3) або 0. Рядок є коментарем лише якщо після <c>#</c>/<c>##</c>/<c>###</c>
    /// іде пробіл або кінець рядка (за граматикою Fluent). Рядок <c>#foo</c> коментарем НЕ є.
    /// </summary>
    public static int GetCommentLevel(string line)
    {
        int n = 0;
        while (n < line.Length && line[n] == '#')
        {
            n++;
        }

        if (n == 0 || n > 3)
        {
            return 0;
        }

        return n == line.Length || line[n] == ' ' ? n : 0;
    }

    /// <summary>Текст коментаря: без префікса # та одного пробілу після нього.</summary>
    public static string GetCommentText(string line, int level)
    {
        string text = line.Length > level ? line.Substring(level) : string.Empty;
        return text.StartsWith(' ') ? text.Substring(1) : text;
    }

    private static bool StartsWithWhitespace(string line) => line.Length > 0 && (line[0] == ' ' || line[0] == '\t');

    private static string GetLeadingToken(string line)
    {
        int k = 0;
        while (k < line.Length && IsIdChar(line[k]))
        {
            k++;
        }

        return line.Substring(0, k);
    }

    private static bool IsIdChar(char c) =>
        (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '-';
}
