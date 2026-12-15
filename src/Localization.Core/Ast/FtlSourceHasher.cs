using System.Security.Cryptography;
using System.Text;

namespace Localization.Core.Ast;

/// <summary>
/// Стабільний хеш англійського значення.
///
/// Хеш рахується від структурного представлення, а не від сирого тексту файла, тому:
///  - зміна відступів, порожніх рядків, коментарів або переносу запису в інший файл хеш НЕ змінює;
///  - будь-яка зміна тексту (включно з пробілами всередині), змінних, функцій, селекторів чи їхніх варіантів хеш змінює;
///  - різниця CRLF/LF не впливає (переноси нормалізуються до LF).
///
/// Серіалізація ін'єктивна: рядки записуються з префіксом довжини, списки — з лічильником.
/// Формат позначений версією; змінюючи його, треба підвищити <see cref="FormatVersion"/>.
/// </summary>
public static class FtlSourceHasher
{
    public const string FormatVersion = "FTLHASH1";

    public static string Compute(FtlPattern pattern)
    {
        var sb = new StringBuilder();
        sb.Append(FormatVersion).Append('\n');
        WritePattern(sb, pattern);
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static void WriteString(StringBuilder sb, string? value)
    {
        if (value is null)
        {
            sb.Append('~');
            return;
        }

        sb.Append('S').Append(value.Length).Append(':').Append(value);
    }

    private static string NormalizeLineEndings(string value) => value.Replace("\r\n", "\n");

    private static void WritePattern(StringBuilder sb, FtlPattern pattern)
    {
        sb.Append("P").Append(pattern.Elements.Count).Append('[');
        foreach (FtlNode element in pattern.Elements)
        {
            WriteNode(sb, element);
        }

        sb.Append(']');
    }

    private static void WriteArguments(StringBuilder sb, FtlCallArguments arguments)
    {
        sb.Append('(').Append(arguments.Positional.Count).Append('#');
        foreach (FtlNode positional in arguments.Positional)
        {
            WriteNode(sb, positional);
        }

        sb.Append(arguments.Named.Count).Append('#');
        foreach (FtlNamedArgument named in arguments.Named)
        {
            WriteString(sb, named.Name);
            WriteNode(sb, named.Value);
        }

        sb.Append(')');
    }

    private static void WriteNode(StringBuilder sb, FtlNode node)
    {
        switch (node)
        {
            case TextNode text:
                sb.Append('T');
                WriteString(sb, NormalizeLineEndings(text.Text));
                break;
            case PlaceableNode placeable:
                sb.Append('{');
                WriteNode(sb, placeable.Expression);
                sb.Append('}');
                break;
            case VariableNode variable:
                sb.Append('V');
                WriteString(sb, variable.Name);
                break;
            case StringLiteralNode literal:
                sb.Append('L');
                WriteString(sb, NormalizeLineEndings(literal.Value));
                break;
            case NumberLiteralNode number:
                sb.Append('N');
                WriteString(sb, number.Value);
                break;
            case FunctionCallNode function:
                sb.Append('F');
                WriteString(sb, function.Name);
                WriteArguments(sb, function.Arguments);
                break;
            case MessageReferenceNode message:
                sb.Append('M');
                WriteString(sb, message.Id);
                WriteString(sb, message.Attribute);
                break;
            case TermReferenceNode term:
                sb.Append('R');
                WriteString(sb, term.Id);
                WriteString(sb, term.Attribute);
                if (term.Arguments is null)
                {
                    sb.Append('~');
                }
                else
                {
                    WriteArguments(sb, term.Arguments);
                }

                break;
            case SelectNode selectNode:
                sb.Append('?');
                WriteNode(sb, selectNode.Selector);
                sb.Append(selectNode.Variants.Count).Append('#');
                foreach (FtlVariant variant in selectNode.Variants)
                {
                    sb.Append('[');
                    WriteString(sb, variant.Key);
                    sb.Append(variant.IsNumericKey ? '1' : '0');
                    sb.Append(variant.IsDefault ? '1' : '0');
                    WritePattern(sb, variant.Value);
                    sb.Append(']');
                }

                break;
            case UnsupportedNode unsupported:
                sb.Append('U');
                WriteString(sb, unsupported.Description);
                break;
            default:
                throw new InvalidOperationException($"Unknown FTL node type: {node.GetType().FullName}");
        }
    }
}
