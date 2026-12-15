using System.Security.Cryptography;
using System.Text;
using Localization.Core.Ast;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;
using Localization.FtlReader.Parsing;
using Localization.FtlReader.Source;

namespace Localization.FtlReader.Extraction;

public sealed record FtlFileReadResult(
    FtlFileResult File,
    IReadOnlyList<FtlEntry> Entries,
    IReadOnlyList<FtlDiagnostic> Diagnostics,
    IReadOnlyDictionary<string, int> FunctionUsage,
    int CompatEntryCount,
    IReadOnlyDictionary<string, int>? SyntaxErrorKinds = null,
    int MalformedCommentCount = 0);

/// <summary>
/// Читає один FTL-файл (текст у пам'яті) і повертає перекладні одиниці з усіма метаданими.
/// Парсинг Fluent виконує Linguini; цей клас лише об'єднує AST, позиції у файлі та аналіз.
/// </summary>
public sealed class FtlFileReader
{
    private readonly FunctionRuleSet _rules;

    public FtlFileReader(FunctionRuleSet? rules = null)
    {
        _rules = rules ?? FunctionRuleSet.Default;
    }

    public FtlFileReadResult Read(string relativePath, string text)
    {
        string normalized = TextNormalizer.Normalize(text);
        string contentHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized))).ToLowerInvariant();
        try
        {
            return ReadCore(relativePath, normalized, contentHash);
        }
        catch (Exception ex)
        {
            var diagnostic = new FtlDiagnostic(
                DiagnosticSeverity.Error,
                FtlDiagnosticCodes.UnexpectedParserFailure,
                $"Збій під час розбору файла: {ex.GetType().Name}: {ex.Message}",
                relativePath);
            return Failed(relativePath, contentHash, diagnostic);
        }
    }

    /// <summary>Результат для файла, який не вдалося прочитати (I/O, кодування).</summary>
    public static FtlFileReadResult Failed(string relativePath, string contentHash, FtlDiagnostic diagnostic) =>
        new(
            new FtlFileResult(relativePath, FtlFileStatus.Failed, contentHash, 0, 0, Array.Empty<FtlComment>()),
            Array.Empty<FtlEntry>(),
            new[] { diagnostic },
            new Dictionary<string, int>(),
            0);

    private FtlFileReadResult ReadCore(string relativePath, string normalized, string contentHash)
    {
        var doc = new SourceDocument(normalized);
        ParsedFile parsed = LinguiniFileParser.Parse(doc, relativePath);
        var diagnostics = new List<FtlDiagnostic>(parsed.Diagnostics);

        IReadOnlyList<SourceBlock> blocks = SourceBlockScanner.Scan(doc);
        var junkRanges = parsed.Errors.Select(e => (Start: e.SliceStart, End: e.SliceEnd)).ToList();
        var requests = parsed.Entries
            .Select(e => new AlignmentRequest((e.IsTerm ? "-" : string.Empty) + e.Id, e.Attributes.Select(a => a.Name).ToList()))
            .ToList();
        EntryAlignmentResult alignment = EntryAligner.Align(doc, blocks, requests, junkRanges);
        foreach (AlignmentIssue issue in alignment.Issues)
        {
            diagnostics.Add(new FtlDiagnostic(
                DiagnosticSeverity.Warning,
                FtlDiagnosticCodes.SourceAlignmentFailed,
                issue.Message,
                relativePath,
                issue.Line > 0 ? issue.Line : null));
        }

        var entries = new List<FtlEntry>();
        var attachedCommentStarts = new HashSet<int>();
        var functionUsage = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int i = 0; i < parsed.Entries.Count; i++)
        {
            ParsedEntry parsedEntry = parsed.Entries[i];
            EntryLayout? layout = alignment.Layouts[i];
            if (layout?.LeadingCommentBlock is not null)
            {
                attachedCommentStarts.Add(layout.LeadingCommentBlock.StartLine);
            }

            BuildUnits(doc, relativePath, parsedEntry, layout, entries);
        }

        foreach (FtlEntry entry in entries)
        {
            NodeWalker.Walk(entry.AstData, node =>
            {
                if (node is FunctionCallNode function)
                {
                    functionUsage[function.Name] = functionUsage.TryGetValue(function.Name, out int count) ? count + 1 : 1;
                }
            });
        }

        var standalone = new List<FtlComment>();
        foreach (SourceBlock block in blocks)
        {
            if (block.Kind == SourceBlockKind.Comment && !attachedCommentStarts.Contains(block.StartLine))
            {
                standalone.Add(new FtlComment(block.CommentLevel, CommentText(doc, block), block.StartLine, block.EndLine));
            }
        }

        // Некоректні "#..." (FTL102) не є синтаксичними помилками: контент не втрачено, статус файла не погіршується.
        // Їхні діапазони вище все одно передано вирівнювачу записів (junkRanges).
        List<ParsedSyntaxError> realErrors = parsed.Errors.Where(e => !e.IsMalformedComment).ToList();
        int syntaxErrors = realErrors.Count;
        var errorKinds = realErrors
            .GroupBy(e => e.Kind, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var file = new FtlFileResult(
            relativePath,
            syntaxErrors > 0 ? FtlFileStatus.ParsedWithErrors : FtlFileStatus.Parsed,
            contentHash,
            entries.Count,
            syntaxErrors,
            standalone);

        return new FtlFileReadResult(
            file,
            entries,
            diagnostics,
            functionUsage,
            parsed.Entries.Count(e => e.RecoveredByCompatMode),
            errorKinds,
            parsed.Errors.Count(e => e.IsMalformedComment));
    }

    private void BuildUnits(SourceDocument doc, string relativePath, ParsedEntry parsed, EntryLayout? layout, List<FtlEntry> output)
    {
        int start = layout?.StartLine ?? 0;
        int end = layout?.EndLine ?? 0;
        string entryRaw = layout is null ? string.Empty : doc.GetRange(start, end);

        var leading = new List<string>();
        if (layout?.LeadingCommentBlock is SourceBlock leadingBlock)
        {
            leading.Add(CommentText(doc, leadingBlock));
        }

        string? group = layout?.GroupCommentBlock is SourceBlock groupBlock ? CommentText(doc, groupBlock) : null;
        bool hasAttributes = parsed.Attributes.Count > 0;

        IReadOnlyList<int> attributeLines = layout?.AttributeStartLines ?? Array.Empty<int>();
        int firstAttributeLine = attributeLines.FirstOrDefault(l => l > 0);

        if (parsed.Value is not null)
        {
            int valueEnd = end;
            if (layout is not null && firstAttributeLine > 0)
            {
                valueEnd = TrimBlankEnd(doc, start, firstAttributeLine - 1);
            }

            output.Add(BuildUnit(
                parsed.IsTerm ? EntryKind.Term : EntryKind.Message,
                parsed.Id,
                null,
                parsed.Value,
                start,
                valueEnd,
                hasAttributes,
                entryRaw,
                doc,
                relativePath,
                leading,
                group));
        }

        for (int a = 0; a < parsed.Attributes.Count; a++)
        {
            ParsedAttribute attribute = parsed.Attributes[a];
            int attributeStart = start;
            int attributeEnd = end;
            if (layout is not null && a < attributeLines.Count && attributeLines[a] > 0)
            {
                attributeStart = attributeLines[a];
                int nextStart = 0;
                for (int b = a + 1; b < attributeLines.Count; b++)
                {
                    if (attributeLines[b] > 0)
                    {
                        nextStart = attributeLines[b];
                        break;
                    }
                }

                attributeEnd = nextStart > 0 ? TrimBlankEnd(doc, attributeStart, nextStart - 1) : end;
            }

            output.Add(BuildUnit(
                parsed.IsTerm ? EntryKind.TermAttribute : EntryKind.MessageAttribute,
                parsed.Id,
                attribute.Name,
                attribute.Value,
                attributeStart,
                attributeEnd,
                true,
                entryRaw,
                doc,
                relativePath,
                leading,
                group));
        }
    }

    private FtlEntry BuildUnit(
        EntryKind kind,
        string id,
        string? attributeName,
        FtlPattern pattern,
        int startLine,
        int endLine,
        bool hasAttributes,
        string entryRaw,
        SourceDocument doc,
        string relativePath,
        IReadOnlyList<string> leading,
        string? group)
    {
        string raw = startLine > 0 ? doc.GetRange(startLine, endLine) : string.Empty;
        bool multiline = endLine > startLine;
        IReadOnlyList<string> tags = TagGenerator.Generate(pattern, multiline, hasAttributes, leading.Count > 0, _rules);

        return new FtlEntry(
            EntryKeys.For(kind, id, attributeName),
            kind,
            id,
            attributeName,
            FtlPatternRenderer.Render(pattern),
            raw,
            entryRaw,
            pattern,
            StructureSignatureBuilder.Build(pattern, _rules),
            FtlSourceHasher.Compute(pattern),
            relativePath,
            startLine,
            endLine,
            leading,
            group,
            tags,
            Array.Empty<FtlDiagnostic>());
    }

    private static int TrimBlankEnd(SourceDocument doc, int from, int to)
    {
        while (to > from && doc.IsBlank(to))
        {
            to--;
        }

        return to;
    }

    private static string CommentText(SourceDocument doc, SourceBlock block)
    {
        var lines = new List<string>();
        for (int line = block.StartLine; line <= block.EndLine; line++)
        {
            lines.Add(SourceBlockScanner.GetCommentText(doc.GetLine(line), block.CommentLevel));
        }

        return string.Join("\n", lines);
    }
}
