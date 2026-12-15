namespace Localization.FtlReader.Source;

/// <summary>
/// Нормалізований текст файла з доступом за 1-based номерами рядків і перетворенням зсув → рядок/колонка.
/// Очікує текст, у якому переноси вже нормалізовано до LF.
/// </summary>
public sealed class SourceDocument
{
    private readonly List<string> _lines = new();
    private readonly List<int> _lineStarts = new();

    public SourceDocument(string normalizedText)
    {
        Text = normalizedText;
        int start = 0;
        while (start < normalizedText.Length)
        {
            int newline = normalizedText.IndexOf('\n', start);
            if (newline < 0)
            {
                _lines.Add(normalizedText.Substring(start));
                _lineStarts.Add(start);
                break;
            }

            _lines.Add(normalizedText.Substring(start, newline - start));
            _lineStarts.Add(start);
            start = newline + 1;
        }
    }

    public string Text { get; }

    public int LineCount => _lines.Count;

    public string GetLine(int line) => _lines[line - 1];

    public int GetLineStartOffset(int line) => _lineStarts[line - 1];

    public int GetLineNumber(int offset)
    {
        if (_lineStarts.Count == 0)
        {
            return 1;
        }

        int lo = 0;
        int hi = _lineStarts.Count - 1;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) / 2;
            if (_lineStarts[mid] <= offset)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return lo + 1;
    }

    public int GetColumn(int offset)
    {
        if (_lineStarts.Count == 0)
        {
            return 1;
        }

        int line = GetLineNumber(offset);
        return Math.Max(1, offset - GetLineStartOffset(line) + 1);
    }

    /// <summary>Рядки startLine..endLine включно, з'єднані через LF. Порожній рядок для некоректного діапазону.</summary>
    public string GetRange(int startLine, int endLine)
    {
        if (startLine < 1 || endLine < startLine || endLine > _lines.Count)
        {
            return string.Empty;
        }

        return string.Join("\n", _lines.GetRange(startLine - 1, endLine - startLine + 1));
    }

    public bool IsBlank(int line) => IsBlankText(_lines[line - 1]);

    public static bool IsBlankText(string line)
    {
        foreach (char c in line)
        {
            if (c != ' ' && c != '\t' && c != '\r')
            {
                return false;
            }
        }

        return true;
    }
}
