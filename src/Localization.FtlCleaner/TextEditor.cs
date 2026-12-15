using System.Text;
using Localization.FtlReader.Source;

namespace Localization.FtlCleaner;

/// <summary>Правка одного блока: що саме коментувати/видаляти і чому (для службового маркера).</summary>
internal sealed record EditBlock(
    int StartLine,
    int EndLine,
    int LeadingCommentStartLine,
    IReadOnlyList<CleanReason> Reasons);

/// <summary>
/// Застосовує правки до нормалізованого тексту (LF). Не знає про файли й кодування:
/// BOM і стиль переносів відновлює <see cref="FtlFileCleaner"/>.
/// </summary>
internal static class TextEditor
{
    /// <summary>Службовий префікс маркера в закоментованих блоках; за ним легко знайти зміни (<c>grep FTL-CLEANER</c>).</summary>
    public const string MarkerPrefix = "FTL-CLEANER";

    private const int MaxMarkerMessageLength = 160;

    public static string Apply(SourceDocument doc, IReadOnlyList<EditBlock> blocks, CleanMode mode)
    {
        List<EditBlock> merged = Merge(blocks);
        var output = new List<string>();
        int blockIndex = 0;
        bool afterRemoval = false;
        int line = 1;

        while (line <= doc.LineCount)
        {
            if (blockIndex < merged.Count)
            {
                EditBlock block = merged[blockIndex];
                int from = mode == CleanMode.Remove ? EffectiveRemoveStart(block, blockIndex > 0 ? merged[blockIndex - 1].EndLine : 0) : block.StartLine;
                if (line >= from && line <= block.EndLine)
                {
                    if (mode == CleanMode.Remove)
                    {
                        afterRemoval = true;
                    }
                    else
                    {
                        EmitCommented(doc, block, output);
                        // Порожній рядок після блока: інакше закоментований блок "приклеїться" до наступного запису як його коментар.
                        if (block.EndLine < doc.LineCount && !doc.IsBlank(block.EndLine + 1))
                        {
                            output.Add(string.Empty);
                        }
                    }

                    line = block.EndLine + 1;
                    blockIndex++;
                    continue;
                }
            }

            string text = doc.GetLine(line);
            if (afterRemoval)
            {
                if (SourceDocument.IsBlankText(text) && (output.Count == 0 || SourceDocument.IsBlankText(output[output.Count - 1])))
                {
                    line++;
                    continue;
                }

                afterRemoval = false;
            }

            output.Add(text);
            line++;
        }

        if (afterRemoval)
        {
            while (output.Count > 0 && SourceDocument.IsBlankText(output[output.Count - 1]))
            {
                output.RemoveAt(output.Count - 1);
            }
        }

        string joined = string.Join("\n", output);
        bool endsWithNewline = doc.Text.EndsWith('\n');
        return endsWithNewline && output.Count > 0 ? joined + "\n" : joined;
    }

    /// <summary>
    /// У режимі Remove блок починається з коментаря <c>#</c> безпосередньо перед ним (якщо він не заходить на попередній блок).
    /// Інакше коментар "прилипне" до наступного запису й вводитиме в оману.
    /// </summary>
    private static int EffectiveRemoveStart(EditBlock block, int previousEndLine)
    {
        if (block.LeadingCommentStartLine > 0 && block.LeadingCommentStartLine < block.StartLine)
        {
            return Math.Max(block.LeadingCommentStartLine, previousEndLine + 1);
        }

        return block.StartLine;
    }

    private static void EmitCommented(SourceDocument doc, EditBlock block, List<string> output)
    {
        foreach (CleanReason reason in block.Reasons.Take(5))
        {
            output.Add($"# {MarkerPrefix} [{reason.Code}]: {Sanitize(reason.Message)}");
        }

        for (int i = block.StartLine; i <= block.EndLine; i++)
        {
            string text = doc.GetLine(i);
            if (SourceDocument.IsBlankText(text))
            {
                output.Add("#");
            }
            else if (SourceBlockScanner.GetCommentLevel(text) > 0)
            {
                // Уже коментар: залишаємо як є (не "# # ...").
                output.Add(text);
            }
            else
            {
                output.Add("# " + text);
            }
        }
    }

    private static string Sanitize(string message)
    {
        var sb = new StringBuilder(message.Length);
        bool lastSpace = false;
        foreach (char c in message)
        {
            if (c == '\r' || c == '\n' || c == '\t' || c == ' ')
            {
                if (!lastSpace)
                {
                    sb.Append(' ');
                }

                lastSpace = true;
            }
            else
            {
                sb.Append(c);
                lastSpace = false;
            }
        }

        string result = sb.ToString().Trim();
        return result.Length <= MaxMarkerMessageLength ? result : result.Substring(0, MaxMarkerMessageLength) + "...";
    }

    private static List<EditBlock> Merge(IReadOnlyList<EditBlock> blocks)
    {
        var sorted = blocks.OrderBy(b => b.StartLine).ThenBy(b => b.EndLine).ToList();
        var result = new List<EditBlock>();
        foreach (EditBlock block in sorted)
        {
            if (result.Count > 0 && block.StartLine <= result[result.Count - 1].EndLine)
            {
                EditBlock last = result[result.Count - 1];
                int leading = last.LeadingCommentStartLine;
                if (leading == 0 || (block.LeadingCommentStartLine > 0 && block.LeadingCommentStartLine < leading))
                {
                    leading = block.LeadingCommentStartLine == 0 ? leading : block.LeadingCommentStartLine;
                }

                result[result.Count - 1] = new EditBlock(
                    last.StartLine,
                    Math.Max(last.EndLine, block.EndLine),
                    leading,
                    last.Reasons.Concat(block.Reasons).ToList());
            }
            else
            {
                result.Add(block);
            }
        }

        return result;
    }
}
