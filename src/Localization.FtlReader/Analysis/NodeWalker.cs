using Localization.Core.Ast;

namespace Localization.FtlReader.Analysis;

/// <summary>Обхід власного AST у глибину.</summary>
public static class NodeWalker
{
    /// <param name="onNode">Викликається для кожного вузла (елементи шаблону, вирази, аргументи).</param>
    /// <param name="onPattern">Викликається для шаблону та для кожного вкладеного шаблону (варіанти select).</param>
    public static void Walk(FtlPattern pattern, Action<FtlNode> onNode, Action<FtlPattern>? onPattern = null)
    {
        onPattern?.Invoke(pattern);
        foreach (FtlNode element in pattern.Elements)
        {
            WalkNode(element, onNode, onPattern);
        }
    }

    private static void WalkNode(FtlNode node, Action<FtlNode> onNode, Action<FtlPattern>? onPattern)
    {
        onNode(node);
        switch (node)
        {
            case PlaceableNode placeable:
                WalkNode(placeable.Expression, onNode, onPattern);
                break;
            case FunctionCallNode function:
                WalkArguments(function.Arguments, onNode, onPattern);
                break;
            case TermReferenceNode term when term.Arguments is not null:
                WalkArguments(term.Arguments, onNode, onPattern);
                break;
            case SelectNode selectNode:
                WalkNode(selectNode.Selector, onNode, onPattern);
                foreach (FtlVariant variant in selectNode.Variants)
                {
                    Walk(variant.Value, onNode, onPattern);
                }

                break;
        }
    }

    private static void WalkArguments(FtlCallArguments arguments, Action<FtlNode> onNode, Action<FtlPattern>? onPattern)
    {
        foreach (FtlNode positional in arguments.Positional)
        {
            WalkNode(positional, onNode, onPattern);
        }

        foreach (FtlNamedArgument named in arguments.Named)
        {
            WalkNode(named.Value, onNode, onPattern);
        }
    }
}
