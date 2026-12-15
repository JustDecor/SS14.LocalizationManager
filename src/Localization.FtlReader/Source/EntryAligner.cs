namespace Localization.FtlReader.Source;

/// <param name="ExpectedToken">Очікуваний початок першого рядка: id або "-id" для term.</param>
/// <param name="AttributeNames">Назви атрибутів у порядку оголошення.</param>
public sealed record AlignmentRequest(string ExpectedToken, IReadOnlyList<string> AttributeNames);

/// <param name="AttributeStartLines">Рядок початку кожного атрибута; 0, якщо не знайдено.</param>
/// <param name="LeadingCommentBlock">Одинарний коментар <c>#</c>, що безпосередньо передує запису (без порожнього рядка).</param>
/// <param name="GroupCommentBlock">Найближчий попередній груповий коментар <c>##</c>.</param>
public sealed record EntryLayout(
    int StartLine,
    int EndLine,
    IReadOnlyList<int> AttributeStartLines,
    SourceBlock? LeadingCommentBlock,
    SourceBlock? GroupCommentBlock);

public sealed record AlignmentIssue(int EntryIndex, int Line, string Message);

public sealed record EntryAlignmentResult(IReadOnlyList<EntryLayout?> Layouts, IReadOnlyList<AlignmentIssue> Issues);

/// <summary>
/// Зіставляє записи, розібрані Linguini, із блоками у файлі й визначає точні межі.
///
/// Linguini не повертає початкових позицій записів, а <c>AstLocation.Row</c> — це рядок читача ПІСЛЯ запису.
/// Тому межі визначаються так: початок запису — перший нерозпізнаний блок із очікуваним id (порядок задає парсер);
/// усі наступні некоментарні блоки до початку наступного запису — його продовження (наприклад, <c>}</c> у колонці 0).
/// Діапазони нерозв'язаних Junk виключаються. Метод перевірено на 28 307 записах реального en-US SS14
/// у прототипі проти еталонного парсера (див. docs/ftl-reader.md).
/// </summary>
public static class EntryAligner
{
    public static EntryAlignmentResult Align(
        SourceDocument doc,
        IReadOnlyList<SourceBlock> blocks,
        IReadOnlyList<AlignmentRequest> requests,
        IReadOnlyList<(int Start, int End)> junkRanges)
    {
        var layouts = new EntryLayout?[requests.Count];
        var issues = new List<AlignmentIssue>();

        var blockInJunk = new bool[blocks.Count];
        for (int b = 0; b < blocks.Count; b++)
        {
            foreach ((int start, int end) in junkRanges)
            {
                if (blocks[b].StartOffset >= start && blocks[b].StartOffset < end)
                {
                    blockInJunk[b] = true;
                    break;
                }
            }
        }

        // Найближчий попередній груповий коментар для кожного блоку.
        var groupBefore = new SourceBlock?[blocks.Count];
        SourceBlock? currentGroup = null;
        for (int b = 0; b < blocks.Count; b++)
        {
            groupBefore[b] = currentGroup;
            if (blocks[b].Kind == SourceBlockKind.Comment && blocks[b].CommentLevel == 2)
            {
                currentGroup = blocks[b];
            }
        }

        var startBlockIndex = new int[requests.Count];
        int pos = 0;
        for (int k = 0; k < requests.Count; k++)
        {
            startBlockIndex[k] = -1;
            for (int p = pos; p < blocks.Count; p++)
            {
                SourceBlock candidate = blocks[p];
                if (candidate.Kind == SourceBlockKind.Entry
                    && !blockInJunk[p]
                    && candidate.LeadingToken == requests[k].ExpectedToken)
                {
                    startBlockIndex[k] = p;
                    pos = p + 1;
                    break;
                }
            }

            if (startBlockIndex[k] < 0)
            {
                issues.Add(new AlignmentIssue(k, 0, $"Не знайдено блок початку запису '{requests[k].ExpectedToken}' у вихідному тексті."));
            }
        }

        for (int k = 0; k < requests.Count; k++)
        {
            int bi = startBlockIndex[k];
            if (bi < 0)
            {
                continue;
            }

            int nextStart = -1;
            for (int n = k + 1; n < requests.Count; n++)
            {
                if (startBlockIndex[n] >= 0)
                {
                    nextStart = startBlockIndex[n];
                    break;
                }
            }

            int startLine = blocks[bi].StartLine;
            int endLine = blocks[bi].EndLine;
            for (int j = bi + 1; j < blocks.Count; j++)
            {
                if (blocks[j].Kind == SourceBlockKind.Comment || j == nextStart || blockInJunk[j])
                {
                    break;
                }

                endLine = Math.Max(endLine, blocks[j].EndLine);
            }

            IReadOnlyList<string> names = requests[k].AttributeNames;
            var attributeLines = new int[names.Count];
            int cursor = startLine + 1;
            for (int a = 0; a < names.Count; a++)
            {
                int line = FindAttributeLine(doc, cursor, endLine, names[a]);
                attributeLines[a] = line;
                if (line > 0)
                {
                    cursor = line + 1;
                }
                else
                {
                    issues.Add(new AlignmentIssue(k, startLine, $"Не знайдено рядок атрибута '.{names[a]}' у записі '{requests[k].ExpectedToken}'."));
                }
            }

            SourceBlock? leading = null;
            if (bi > 0)
            {
                SourceBlock previous = blocks[bi - 1];
                if (previous.Kind == SourceBlockKind.Comment && previous.CommentLevel == 1 && previous.EndLine + 1 == startLine)
                {
                    leading = previous;
                }
            }

            layouts[k] = new EntryLayout(startLine, endLine, attributeLines, leading, groupBefore[bi]);
        }

        return new EntryAlignmentResult(layouts, issues);
    }

    private static int FindAttributeLine(SourceDocument doc, int fromLine, int toLine, string name)
    {
        for (int line = fromLine; line <= toLine && line <= doc.LineCount; line++)
        {
            string trimmed = doc.GetLine(line).TrimStart(' ', '\t');
            if (trimmed.Length > name.Length
                && trimmed[0] == '.'
                && string.CompareOrdinal(trimmed, 1, name, 0, name.Length) == 0)
            {
                string rest = trimmed.Substring(1 + name.Length).TrimStart(' ');
                if (rest.StartsWith('='))
                {
                    return line;
                }
            }
        }

        return 0;
    }
}
