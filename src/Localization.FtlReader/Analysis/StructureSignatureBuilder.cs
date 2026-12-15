using Localization.Core.Ast;
using Localization.Core.Models;

namespace Localization.FtlReader.Analysis;

/// <summary>Будує <see cref="StructureSignature"/> зі структури значення.</summary>
public static class StructureSignatureBuilder
{
    public static StructureSignature Build(FtlPattern pattern, FunctionRuleSet rules)
    {
        var variables = new SortedSet<string>(StringComparer.Ordinal);
        var messageRefs = new SortedSet<string>(StringComparer.Ordinal);
        var termRefs = new SortedSet<string>(StringComparer.Ordinal);
        var functions = new List<string>();
        int placeables = 0;
        int selectors = 0;

        NodeWalker.Walk(pattern, node =>
        {
            switch (node)
            {
                case PlaceableNode:
                    placeables++;
                    break;
                case SelectNode:
                    selectors++;
                    break;
                case VariableNode variable:
                    variables.Add(variable.Name);
                    break;
                case MessageReferenceNode message:
                    messageRefs.Add(message.Attribute is null ? message.Id : message.Id + "." + message.Attribute);
                    break;
                case TermReferenceNode term:
                    termRefs.Add(term.Attribute is null ? "-" + term.Id : "-" + term.Id + "." + term.Attribute);
                    break;
                case FunctionCallNode function:
                    functions.Add(DescribeFunction(function, rules));
                    break;
            }
        });

        functions.Sort(StringComparer.Ordinal);
        var markup = MarkupScanner.Scan(pattern).Select(t => t.ToSignatureString()).ToList();
        markup.Sort(StringComparer.Ordinal);

        return new StructureSignature(
            variables.ToList(),
            messageRefs.ToList(),
            termRefs.ToList(),
            functions,
            markup,
            placeables,
            selectors);
    }

    private static string DescribeFunction(FunctionCallNode function, FunctionRuleSet rules)
    {
        var parts = new List<string>();
        for (int i = 0; i < function.Arguments.Positional.Count; i++)
        {
            parts.Add(DescribeArgument(function.Arguments.Positional[i], function.Name, i, rules));
        }

        foreach (FtlNamedArgument named in function.Arguments.Named)
        {
            parts.Add(named.Name + ":" + DescribeArgument(named.Value, function.Name, -1, rules));
        }

        return function.Name + "(" + string.Join(",", parts) + ")";
    }

    private static string DescribeArgument(FtlNode node, string functionName, int positionalIndex, FunctionRuleSet rules)
    {
        switch (node)
        {
            case VariableNode variable:
                return "$" + variable.Name;
            case StringLiteralNode literal:
                return rules.ShouldPreserveLiteral(functionName, positionalIndex) ? "\"" + literal.Value + "\"" : "\"*\"";
            case NumberLiteralNode number:
                return number.Value;
            case MessageReferenceNode message:
                return "ref:" + (message.Attribute is null ? message.Id : message.Id + "." + message.Attribute);
            case TermReferenceNode term:
                return "ref:-" + term.Id;
            case FunctionCallNode nested:
                return DescribeFunction(nested, rules);
            default:
                return "?";
        }
    }
}
