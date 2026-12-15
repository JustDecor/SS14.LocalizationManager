using System.Text;
using Localization.Core.Ast;

namespace Localization.FtlReader.Analysis;

public enum MarkupTagKind
{
    Open,
    Close,
    SelfClosing,
}

public sealed record MarkupTag(MarkupTagKind Kind, string Name)
{
    /// <summary>Рядок для підпису структури: "open:bold", "close:bold", "self:bullet".</summary>
    public string ToSignatureString() => Kind switch
    {
        MarkupTagKind.Open => "open:" + Name,
        MarkupTagKind.Close => "close:" + Name,
        _ => "self:" + Name,
    };
}

/// <summary>
/// Шукає теги розмітки SS14 виду <c>[bold]...[/bold]</c> у ТЕКСТІ значень (це не синтаксис Fluent).
/// Працює поверх AST, а не сирого тексту: шаблон «розгортається» в рядок, у якому
///  - <c>{"["}</c> (StringLiteral) підставляється як звичайний символ <c>[</c>;
///  - SelectExpression розгортається по кожній гілці окремо (<c>[color={$x -> [a] red]A *[b] blue]B}[/color]</c>
///    дає шляхи <c>[color=blue]B[/color]</c> та <c>[color=red]A[/color]</c>);
///  - решта placeables (змінні, функції, посилання) замінюється службовим символом.
/// Екрановані зворотним слешем дужки (<c>\[</c>, <c>\]</c>) тегами не вважаються.
/// Щоб не приймати за розмітку звичайний текст на кшталт "[E]", тег враховується лише якщо він
/// самозакривний, або для його імені в тому ж шляху є і відкривальний, і закривальний тег.
/// Для підпису структури береться шлях за замовчуванням (<c>*[...]</c>); якщо якийсь інший шлях
/// розбалансований — береться саме він, щоб VAL007 не пропустив помилку у не-default гілці.
/// </summary>
public static class MarkupScanner
{
    private const char PlaceableMarker = '\u0001';

    /// <summary>Верхня межа кількості шляхів розгортання (захист від комбінаторного вибуху вкладених select).</summary>
    private const int MaxPaths = 64;

    public static IReadOnlyList<MarkupTag> Scan(FtlPattern pattern)
    {
        List<string> paths = Expand(pattern);
        List<MarkupTag>? first = null;
        foreach (string path in paths)
        {
            List<MarkupTag> tags = AcceptTags(ParseTags(path));
            first ??= tags;
            if (!IsBalanced(tags))
            {
                return tags;
            }
        }

        return first ?? new List<MarkupTag>();
    }

    private static bool IsBalanced(List<MarkupTag> tags)
    {
        var balance = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (MarkupTag tag in tags)
        {
            if (tag.Kind == MarkupTagKind.SelfClosing)
            {
                continue;
            }

            balance[tag.Name] = balance.GetValueOrDefault(tag.Name) + (tag.Kind == MarkupTagKind.Open ? 1 : -1);
        }

        return balance.Values.All(v => v == 0);
    }

    /// <summary>Розгортає шаблон у список рядків; індекс 0 — шлях через default-варіанти.</summary>
    private static List<string> Expand(FtlPattern pattern)
    {
        var paths = new List<string> { string.Empty };
        foreach (FtlNode element in pattern.Elements)
        {
            paths = AppendNode(paths, element);
        }

        return paths;
    }

    private static List<string> AppendNode(List<string> paths, FtlNode node)
    {
        switch (node)
        {
            case TextNode text:
                return Map(paths, p => p + text.Text);
            case StringLiteralNode literal:
                string value = UnescapeLiteral(literal.Value);
                return Map(paths, p => p + value);
            case PlaceableNode placeable:
                return AppendNode(paths, placeable.Expression);
            case SelectNode select:
                return AppendSelect(paths, select);
            default:
                return Map(paths, p => p + PlaceableMarker);
        }
    }

    private static List<string> AppendSelect(List<string> paths, SelectNode select)
    {
        var branches = new List<string>();
        foreach (FtlVariant variant in select.Variants.OrderBy(v => v.IsDefault ? 0 : 1))
        {
            branches.AddRange(Expand(variant.Value));
        }

        if (branches.Count == 0)
        {
            return Map(paths, p => p + PlaceableMarker);
        }

        if ((long)paths.Count * branches.Count > MaxPaths)
        {
            string defaultBranch = branches[0];
            return Map(paths, p => p + defaultBranch);
        }

        var result = new List<string>(paths.Count * branches.Count);
        foreach (string branch in branches)
        {
            foreach (string path in paths)
            {
                result.Add(path + branch);
            }
        }

        // Порядок «branch-major» зберігає індекс 0 = усі default-гілки.
        return result;
    }

    private static List<string> Map(List<string> paths, Func<string, string> append)
    {
        var result = new List<string>(paths.Count);
        foreach (string path in paths)
        {
            result.Add(append(path));
        }

        return result;
    }

    /// <summary>Розкриває escape-послідовності Fluent-літерала: <c>\\</c>, <c>\"</c>, <c>\uXXXX</c>, <c>\UXXXXXX</c>.</summary>
    private static string UnescapeLiteral(string value)
    {
        if (value.IndexOf('\\') < 0)
        {
            return value;
        }

        var sb = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c != '\\' || i + 1 >= value.Length)
            {
                sb.Append(c);
                continue;
            }

            char next = value[i + 1];
            if (next == '\\' || next == '"')
            {
                sb.Append(next);
                i++;
            }
            else if ((next == 'u' || next == 'U') && TryReadHex(value, i + 2, next == 'u' ? 4 : 6, out int codePoint))
            {
                sb.Append(char.ConvertFromUtf32(codePoint));
                i += 1 + (next == 'u' ? 4 : 6);
            }
            else
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static bool TryReadHex(string value, int start, int length, out int codePoint)
    {
        codePoint = 0;
        if (start + length > value.Length)
        {
            return false;
        }

        if (!int.TryParse(value.AsSpan(start, length), System.Globalization.NumberStyles.AllowHexSpecifier,
                System.Globalization.CultureInfo.InvariantCulture, out codePoint))
        {
            return false;
        }

        return codePoint is >= 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF);
    }

    private static List<MarkupTag> AcceptTags(List<MarkupTag> raw)
    {
        var openNames = new HashSet<string>(StringComparer.Ordinal);
        var closeNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (MarkupTag tag in raw)
        {
            if (tag.Kind == MarkupTagKind.Open)
            {
                openNames.Add(tag.Name);
            }
            else if (tag.Kind == MarkupTagKind.Close)
            {
                closeNames.Add(tag.Name);
            }
        }

        var accepted = new List<MarkupTag>();
        foreach (MarkupTag tag in raw)
        {
            bool keep = tag.Kind == MarkupTagKind.SelfClosing
                || (openNames.Contains(tag.Name) && closeNames.Contains(tag.Name));
            if (keep)
            {
                accepted.Add(tag);
            }
        }

        return accepted;
    }

    private static List<MarkupTag> ParseTags(string text)
    {
        var tags = new List<MarkupTag>();
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] != '[' || (i > 0 && text[i - 1] == '\\'))
            {
                i++;
                continue;
            }

            int j = i + 1;
            bool closing = j < text.Length && text[j] == '/';
            if (closing)
            {
                j++;
            }

            int nameStart = j;
            if (j >= text.Length || !IsNameStart(text[j]))
            {
                i++;
                continue;
            }

            while (j < text.Length && IsNameChar(text[j]))
            {
                j++;
            }

            string name = text.Substring(nameStart, j - nameStart);
            if (j >= text.Length)
            {
                break;
            }

            if (closing)
            {
                if (text[j] == ']')
                {
                    tags.Add(new MarkupTag(MarkupTagKind.Close, name));
                    i = j + 1;
                    continue;
                }

                i++;
                continue;
            }

            if (text[j] == ']')
            {
                tags.Add(new MarkupTag(MarkupTagKind.Open, name));
                i = j + 1;
                continue;
            }

            if (text[j] == '/' && j + 1 < text.Length && text[j + 1] == ']')
            {
                tags.Add(new MarkupTag(MarkupTagKind.SelfClosing, name));
                i = j + 2;
                continue;
            }

            if (text[j] == '=' || text[j] == ' ')
            {
                int end = j;
                while (end < text.Length && (text[end] != ']' || text[end - 1] == '\\') && text[end] != '\n' && text[end] != '[')
                {
                    end++;
                }

                if (end < text.Length && text[end] == ']')
                {
                    bool selfClosing = text[end - 1] == '/';
                    tags.Add(new MarkupTag(selfClosing ? MarkupTagKind.SelfClosing : MarkupTagKind.Open, name));
                    i = end + 1;
                    continue;
                }
            }

            i++;
        }

        return tags;
    }

    private static bool IsNameStart(char c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');

    private static bool IsNameChar(char c) => IsNameStart(c) || (c >= '0' && c <= '9') || c == '_' || c == '-';
}
