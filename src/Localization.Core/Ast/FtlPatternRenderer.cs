using System.Text;

namespace Localization.Core.Ast;

/// <summary>
/// Відтворює значення у вигляді, зручному для людини (поле <c>SourceText</c>).
/// Це представлення ЛИШЕ для показу: воно не є джерелом для хешу й не гарантує
/// побайтової відповідності вихідному FTL-форматуванню (відступи варіантів нормалізуються).
/// </summary>
public static class FtlPatternRenderer
{
    public static string Render(FtlPattern pattern)
    {
        var sb = new StringBuilder();
        AppendPattern(sb, pattern);
        return sb.ToString();
    }

    private static void AppendPattern(StringBuilder sb, FtlPattern pattern)
    {
        foreach (FtlNode element in pattern.Elements)
        {
            switch (element)
            {
                case TextNode text:
                    sb.Append(text.Text);
                    break;
                case PlaceableNode placeable:
                    AppendPlaceable(sb, placeable);
                    break;
                default:
                    AppendExpression(sb, element);
                    break;
            }
        }
    }

    private static void AppendPlaceable(StringBuilder sb, PlaceableNode placeable)
    {
        if (placeable.Expression is SelectNode selectNode)
        {
            sb.Append("{ ");
            AppendExpression(sb, selectNode.Selector);
            sb.Append(" ->\n");
            foreach (FtlVariant variant in selectNode.Variants)
            {
                sb.Append(variant.IsDefault ? "   *[" : "    [");
                sb.Append(variant.Key).Append("] ");
                AppendPattern(sb, variant.Value);
                sb.Append('\n');
            }

            sb.Append('}');
            return;
        }

        sb.Append("{ ");
        AppendExpression(sb, placeable.Expression);
        sb.Append(" }");
    }

    private static void AppendArguments(StringBuilder sb, FtlCallArguments arguments)
    {
        sb.Append('(');
        bool first = true;
        foreach (FtlNode positional in arguments.Positional)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            AppendExpression(sb, positional);
        }

        foreach (FtlNamedArgument named in arguments.Named)
        {
            if (!first)
            {
                sb.Append(", ");
            }

            first = false;
            sb.Append(named.Name).Append(": ");
            AppendExpression(sb, named.Value);
        }

        sb.Append(')');
    }

    private static void AppendExpression(StringBuilder sb, FtlNode node)
    {
        switch (node)
        {
            case VariableNode variable:
                sb.Append('$').Append(variable.Name);
                break;
            case StringLiteralNode literal:
                sb.Append('"').Append(literal.Value).Append('"');
                break;
            case NumberLiteralNode number:
                sb.Append(number.Value);
                break;
            case FunctionCallNode function:
                sb.Append(function.Name);
                AppendArguments(sb, function.Arguments);
                break;
            case MessageReferenceNode message:
                sb.Append(message.Id);
                if (message.Attribute is not null)
                {
                    sb.Append('.').Append(message.Attribute);
                }

                break;
            case TermReferenceNode term:
                sb.Append('-').Append(term.Id);
                if (term.Attribute is not null)
                {
                    sb.Append('.').Append(term.Attribute);
                }

                if (term.Arguments is not null)
                {
                    AppendArguments(sb, term.Arguments);
                }

                break;
            case PlaceableNode placeable:
                AppendPlaceable(sb, placeable);
                break;
            case SelectNode selectNode:
                // Select без обгортки-placeable в нормі не трапляється; показуємо компактно.
                AppendPlaceable(sb, new PlaceableNode(selectNode));
                break;
            case TextNode text:
                sb.Append(text.Text);
                break;
            case UnsupportedNode unsupported:
                sb.Append("{?").Append(unsupported.Description).Append("?}");
                break;
        }
    }
}
