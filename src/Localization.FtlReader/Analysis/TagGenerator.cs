using Localization.Core.Ast;
using Localization.Core.Models;

namespace Localization.FtlReader.Analysis;

/// <summary>Автоматичні теги одиниці, виведені з AST. Ручний тег ManualReview тут не виставляється.</summary>
public static class TagGenerator
{
    /// <param name="isMultiline">Значення одиниці займає більше одного рядка у вихідному файлі.</param>
    /// <param name="hasAttributes">Одиниця пов'язана з атрибутами: це атрибут, або message/term, що їх має.</param>
    public static IReadOnlyList<string> Generate(
        FtlPattern pattern,
        bool isMultiline,
        bool hasAttributes,
        bool hasLeadingComments,
        FunctionRuleSet rules)
    {
        var tags = new SortedSet<string>(StringComparer.Ordinal);

        if (isMultiline)
        {
            tags.Add(EntryTags.Multiline);
        }

        if (hasAttributes)
        {
            tags.Add(EntryTags.HasAttributes);
        }

        if (hasLeadingComments)
        {
            tags.Add(EntryTags.HasComments);
        }

        bool textAfterPlaceable = false;
        NodeWalker.Walk(
            pattern,
            node =>
            {
                switch (node)
                {
                    case PlaceableNode:
                        tags.Add(EntryTags.HasPlaceables);
                        break;
                    case VariableNode:
                        tags.Add(EntryTags.HasVariables);
                        break;
                    case SelectNode:
                        tags.Add(EntryTags.HasSelectors);
                        break;
                    case FunctionCallNode function:
                        tags.Add(EntryTags.HasFunctions);
                        if (rules.IsSs14GrammarFunction(function.Name))
                        {
                            tags.Add(EntryTags.HasSs14GrammarFunctions);
                        }

                        break;
                    case TermReferenceNode:
                        tags.Add(EntryTags.HasTerms);
                        break;
                    case MessageReferenceNode:
                        tags.Add(EntryTags.HasMessageReferences);
                        break;
                    case StringLiteralNode:
                        tags.Add(EntryTags.HasStringLiterals);
                        break;
                }
            },
            p =>
            {
                bool seenPlaceable = false;
                foreach (FtlNode element in p.Elements)
                {
                    if (element is PlaceableNode)
                    {
                        seenPlaceable = true;
                    }
                    else if (seenPlaceable && element is TextNode text && !string.IsNullOrWhiteSpace(text.Text))
                    {
                        textAfterPlaceable = true;
                    }
                }
            });

        if (textAfterPlaceable)
        {
            tags.Add(EntryTags.HasTextAfterPlaceable);
        }

        if (MarkupScanner.Scan(pattern).Count > 0)
        {
            tags.Add(EntryTags.HasMarkup);
        }

        return tags.ToList();
    }
}
