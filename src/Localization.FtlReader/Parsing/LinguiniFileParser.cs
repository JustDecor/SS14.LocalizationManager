using Linguini.Syntax.Ast;
using Linguini.Syntax.Parser;
using Linguini.Syntax.Parser.Error;
using Localization.Core.Ast;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Source;
using FluentAttribute = Linguini.Syntax.Ast.Attribute;

namespace Localization.FtlReader.Parsing;

/// <summary>
/// Єдине місце, яке знає про типи Linguini. Перетворює AST Linguini на власну модель
/// (<see cref="FtlPattern"/>) і повертає синтаксичні помилки. Використовує лише члени API,
/// що однакові у Linguini.Syntax v0.10.2 і v0.12.0.
///
/// Режим сумісності з SS14: гра приймає терми зі змінними в іменованих аргументах
/// (<c>-term(name: $var)</c>), а Linguini 0.10.2 у стандартному режимі відхиляє їх (ExpectedLiteral).
/// Experimental-режим для всього файла вмикати не можна: він "з'їдає" дефіс на початку тексту
/// після placeable (у реальних даних є <c>{$a}-{$b}</c>). Тому режим застосовується лише до
/// фрагментів, які стандартний парсер відхилив, і кожен такий запис отримує діагностику FTL101.
/// </summary>
public static class LinguiniFileParser
{
    public static ParsedFile Parse(SourceDocument doc, string relativePath)
    {
        Resource resource = LinguiniParser.FromFragment(doc.Text, relativePath).ParseWithComments();

        var entries = new List<ParsedEntry>();
        var errors = new List<ParsedSyntaxError>();
        var diagnostics = new List<FtlDiagnostic>();

        // i-й Junk у Entries відповідає i-й помилці в Errors (обидва додаються разом у AddError).
        int errorIndex = 0;
        foreach (IEntry entry in resource.Entries)
        {
            switch (entry)
            {
                case AstMessage message:
                    entries.Add(MapMessage(message, false, relativePath, diagnostics));
                    break;
                case AstTerm term:
                    entries.Add(MapTerm(term, false, relativePath, diagnostics));
                    break;
                case Junk junk:
                {
                    ParseError? error = errorIndex < resource.Errors.Count ? resource.Errors[errorIndex] : null;
                    errorIndex++;
                    HandleJunk(doc, relativePath, junk, error, entries, errors, diagnostics);
                    break;
                }
            }
        }

        return new ParsedFile(entries, errors, diagnostics);
    }

    private static void HandleJunk(
        SourceDocument doc,
        string relativePath,
        Junk junk,
        ParseError? error,
        List<ParsedEntry> entries,
        List<ParsedSyntaxError> errors,
        List<FtlDiagnostic> diagnostics)
    {
        int length = doc.Text.Length;
        int sliceStart = -1;
        int sliceEnd = -1;
        if (error?.Slice is Range slice)
        {
            sliceStart = slice.Start.GetOffset(length);
            sliceEnd = slice.End.GetOffset(length);
        }

        int errorOffset = sliceStart;
        if (error is not null)
        {
            errorOffset = error.Position.Start.GetOffset(length);
        }

        string junkText = junk.Content.ToString();

        // Linguini повертає Junk, що починається з '#', лише коли розбір коментаря не вдався на першому рядку
        // (GetEntry: case '#' -> TryGetComment -> ExpectedToken ' '). Тобто це завжди "#" без пробілу, а не зламаний запис.
        if (IsMalformedComment(junkText))
        {
            errors.Add(new ParsedSyntaxError(
                error?.Kind.ToString() ?? "Unknown",
                error?.Message ?? "Некоректний коментар.",
                errorOffset,
                sliceStart,
                sliceEnd,
                IsMalformedComment: true));

            int commentLine = errorOffset >= 0 ? doc.GetLineNumber(errorOffset) : 1;
            int commentColumn = errorOffset >= 0 ? doc.GetColumn(errorOffset) : 1;
            diagnostics.Add(new FtlDiagnostic(
                DiagnosticSeverity.Warning,
                FtlDiagnosticCodes.MalformedComment,
                "Рядок починається з '#' без пробілу, тому це не коментар Fluent, і Linguini/SS14 відкидає його як Junk "
                + $"(імовірно, закоментований запис): {FirstLineSnippet(junkText)}",
                relativePath,
                commentLine,
                commentColumn));
            return;
        }

        ParsedEntry? recovered = TryParseInCompatMode(junkText, relativePath, diagnostics);
        if (recovered is not null)
        {
            entries.Add(recovered);
            int line = sliceStart >= 0 ? doc.GetLineNumber(sliceStart) : 1;
            diagnostics.Add(new FtlDiagnostic(
                DiagnosticSeverity.Info,
                FtlDiagnosticCodes.Ss14CompatEntry,
                $"Запис '{(recovered.IsTerm ? "-" : string.Empty)}{recovered.Id}' не проходить стандартний Fluent у Linguini "
                + "(імовірно, змінна як аргумент терма), але допустимий у SS14. Прийнято в режимі сумісності.",
                relativePath,
                line));
            return;
        }

        string kind = error?.Kind.ToString() ?? "Unknown";
        string message = error?.Message ?? "Синтаксична помилка.";
        errors.Add(new ParsedSyntaxError(kind, message, errorOffset, sliceStart, sliceEnd));

        int errorLine = errorOffset >= 0 ? doc.GetLineNumber(errorOffset) : 1;
        int errorColumn = errorOffset >= 0 ? doc.GetColumn(errorOffset) : 1;
        diagnostics.Add(new FtlDiagnostic(
            DiagnosticSeverity.Error,
            FtlDiagnosticCodes.SyntaxError,
            $"{kind}: {message}",
            relativePath,
            errorLine,
            errorColumn));
    }

    internal static bool IsMalformedComment(string junkText) => junkText.TrimStart().StartsWith('#');

    private static string FirstLineSnippet(string junkText)
    {
        string line = junkText.TrimStart();
        int newline = line.IndexOfAny(new[] { '\r', '\n' });
        if (newline >= 0)
        {
            line = line[..newline];
        }

        line = line.TrimEnd();
        return line.Length <= 60 ? line : line[..60] + "…";
    }

    private static ParsedEntry? TryParseInCompatMode(string junkText, string relativePath, List<FtlDiagnostic> diagnostics)
    {
        try
        {
            Resource resource = LinguiniParser.FromFragment(junkText, relativePath, true).ParseWithComments();
            if (resource.Errors.Count != 0)
            {
                return null;
            }

            ParsedEntry? found = null;
            int count = 0;
            foreach (IEntry entry in resource.Entries)
            {
                if (entry is AstMessage message)
                {
                    found = MapMessage(message, true, relativePath, diagnostics);
                    count++;
                }
                else if (entry is AstTerm term)
                {
                    found = MapTerm(term, true, relativePath, diagnostics);
                    count++;
                }
                else if (entry is Junk)
                {
                    return null;
                }
            }

            return count == 1 ? found : null;
        }
        catch (Exception)
        {
            // Режим сумісності — лише спроба врятувати запис. Збій означає, що лишається початкова синтаксична помилка.
            return null;
        }
    }

    private static ParsedEntry MapMessage(AstMessage message, bool compat, string relativePath, List<FtlDiagnostic> diagnostics)
    {
        var context = new MappingContext();
        FtlPattern? value = message.Value is null ? null : MapPattern(message.Value, context);
        IReadOnlyList<ParsedAttribute> attributes = MapAttributes(message.Attributes, context);
        string id = message.Id.Name.ToString();
        ReportUnsupported(context, id, relativePath, diagnostics);
        return new ParsedEntry(false, id, value, attributes, compat);
    }

    private static ParsedEntry MapTerm(AstTerm term, bool compat, string relativePath, List<FtlDiagnostic> diagnostics)
    {
        var context = new MappingContext();
        FtlPattern value = MapPattern(term.Value, context);
        IReadOnlyList<ParsedAttribute> attributes = MapAttributes(term.Attributes, context);
        string id = term.Id.Name.ToString();
        ReportUnsupported(context, "-" + id, relativePath, diagnostics);
        return new ParsedEntry(true, id, value, attributes, compat);
    }

    private static void ReportUnsupported(MappingContext context, string id, string relativePath, List<FtlDiagnostic> diagnostics)
    {
        if (context.Unsupported.Count == 0)
        {
            return;
        }

        diagnostics.Add(new FtlDiagnostic(
            DiagnosticSeverity.Warning,
            FtlDiagnosticCodes.UnsupportedAstNode,
            $"У записі '{id}' є конструкції, які не відображені у власну модель: {string.Join(", ", context.Unsupported.Distinct())}.",
            relativePath));
    }

    private static IReadOnlyList<ParsedAttribute> MapAttributes(List<FluentAttribute> attributes, MappingContext context)
    {
        var result = new List<ParsedAttribute>();
        foreach (FluentAttribute attribute in attributes)
        {
            result.Add(new ParsedAttribute(attribute.Id.Name.ToString(), MapPattern(attribute.Value, context)));
        }

        return result;
    }

    private static FtlPattern MapPattern(Pattern pattern, MappingContext context)
    {
        var elements = new List<FtlNode>();
        foreach (IPatternElement element in pattern.Elements)
        {
            switch (element)
            {
                case TextLiteral text:
                    elements.Add(new TextNode(text.Value.ToString()));
                    break;
                case Placeable placeable:
                    elements.Add(new PlaceableNode(MapExpression(placeable.Expression, context)));
                    break;
                default:
                    context.Unsupported.Add(element.GetType().Name);
                    elements.Add(new UnsupportedNode(element.GetType().Name));
                    break;
            }
        }

        return new FtlPattern(elements);
    }

    private static FtlNode MapExpression(IExpression expression, MappingContext context)
    {
        switch (expression)
        {
            case SelectExpression selectExpr:
                return MapSelect(selectExpr, context);
            case Placeable nested:
                return new PlaceableNode(MapExpression(nested.Expression, context));
            case VariableReference variable:
                return new VariableNode(variable.Id.Name.ToString());
            case TextLiteral text:
                // У позиції виразу TextLiteral — це рядковий літерал "..." (текст шаблону обробляється в MapPattern).
                return new StringLiteralNode(text.Value.ToString());
            case NumberLiteral number:
                return new NumberLiteralNode(number.Value.ToString());
            case FunctionReference function:
                return new FunctionCallNode(function.Id.Name.ToString(), MapArguments(function.Arguments, context));
            case MessageReference message:
                return new MessageReferenceNode(message.Id.Name.ToString(), message.Attribute?.Name.ToString());
            case TermReference term:
                return new TermReferenceNode(
                    term.Id.Name.ToString(),
                    term.Attribute?.Name.ToString(),
                    term.Arguments.HasValue ? MapArguments(term.Arguments.Value, context) : null);
            default:
                context.Unsupported.Add(expression.GetType().Name);
                return new UnsupportedNode(expression.GetType().Name);
        }
    }

    private static FtlNode MapSelect(SelectExpression selectExpr, MappingContext context)
    {
        FtlNode selectorNode = MapExpression(selectExpr.Selector, context);
        var variants = new List<FtlVariant>();
        foreach (Variant variant in selectExpr.Variants)
        {
            variants.Add(new FtlVariant(
                variant.Key.ToString(),
                variant.Type == VariantType.NumberLiteral,
                variant.IsDefault,
                MapPattern(variant.Value, context)));
        }

        return new SelectNode(selectorNode, variants);
    }

    private static FtlCallArguments MapArguments(CallArguments arguments, MappingContext context)
    {
        var positional = new List<FtlNode>();
        if (arguments.PositionalArgs is not null)
        {
            foreach (IInlineExpression argument in arguments.PositionalArgs)
            {
                positional.Add(MapExpression(argument, context));
            }
        }

        var named = new List<FtlNamedArgument>();
        if (arguments.NamedArgs is not null)
        {
            foreach (NamedArgument argument in arguments.NamedArgs)
            {
                named.Add(new FtlNamedArgument(argument.Name.Name.ToString(), MapExpression(argument.Value, context)));
            }
        }

        return new FtlCallArguments(positional, named);
    }

    private sealed class MappingContext
    {
        public List<string> Unsupported { get; } = new();
    }
}
