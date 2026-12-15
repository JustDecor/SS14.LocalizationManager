using System.Text;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;

namespace Localization.RepositoryScanner.Prototypes;

public sealed record PrototypeConversionResult(
    IReadOnlyList<FtlEntry> Entries,
    PrototypeConversionSummary Summary,
    IReadOnlyList<PrototypeScanDiagnostic> Diagnostics);

public sealed record PrototypeConversionSummary(
    int Prototypes,
    int LiteralFields,
    int ReferencedFields,
    int GeneratedEntries,
    int SkippedExisting,
    int UnmappedFields,
    int FailedBlocks);

/// <summary>
/// Перетворює YAML-прототипи на звичайні FTL-одиниці зі стандартними ключами SS14 (без зміни YAML-файлів).
/// Текст із YAML стає значенням FTL, парситься справжнім <see cref="FtlFileReader"/> (той самий AST, хеш,
/// підпис структури й теги, що в інших записів), тому далі працюють усі наявні правила зіставлення й голосування.
/// Ключі, які вже є в FTL-скані, не дублюються (FTL — джерело істини).
/// </summary>
public sealed class PrototypeFtlConverter
{
    private readonly FtlFileReader _reader;

    public PrototypeFtlConverter(FtlFileReader? reader = null)
    {
        _reader = reader ?? new FtlFileReader();
    }

    public PrototypeConversionResult Convert(
        PrototypeScanResult scan,
        KnownFluentKeys known,
        string pathPrefix = "Resources/Prototypes")
    {
        ArgumentNullException.ThrowIfNull(scan);
        ArgumentNullException.ThrowIfNull(known);

        var entries = new List<FtlEntry>();
        var generatedKeys = new HashSet<string>(StringComparer.Ordinal);
        var diagnostics = new List<PrototypeScanDiagnostic>(scan.Diagnostics);
        var seenPrototypeIds = new HashSet<string>(StringComparer.Ordinal);
        int prototypes = 0, literalFields = 0, referencedFields = 0, skippedExisting = 0, unmappedFields = 0, failedBlocks = 0;
        int generatedEntries = 0;

        string prefix = pathPrefix.Replace('\\', '/').Trim('/');

        foreach (PrototypeDefinition prototype in scan.Prototypes)
        {
            // abstract-прототипи не є окремими об'єктами гри; їхні поля успадковуються конкретними нащадками.
            if (prototype.Abstract)
            {
                continue;
            }

            if (!seenPrototypeIds.Add(prototype.Id))
            {
                continue;
            }

            prototypes++;
            IReadOnlyList<PrototypeFieldMapping> mappings = PrototypeKeyMapper.Map(prototype, known);

            var literalByFluentId = new Dictionary<string, List<PrototypeFieldMapping>>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (PrototypeFieldMapping mapping in mappings)
            {
                if (mapping.Kind == PrototypeValueKind.Reference)
                {
                    referencedFields++;
                    continue;
                }

                literalFields++;
                if (mapping.Target is null)
                {
                    unmappedFields++;
                    continue;
                }

                if (!literalByFluentId.TryGetValue(mapping.Target.FluentId, out List<PrototypeFieldMapping>? list))
                {
                    list = new List<PrototypeFieldMapping>();
                    literalByFluentId[mapping.Target.FluentId] = list;
                    order.Add(mapping.Target.FluentId);
                }

                list.Add(mapping);
            }

            foreach (string fluentId in order)
            {
                List<PrototypeFieldMapping> fields = literalByFluentId[fluentId];
                var wanted = new List<PrototypeFieldMapping>();
                foreach (PrototypeFieldMapping mapping in fields)
                {
                    PrototypeKeyTarget target = mapping.Target!;
                    string key = target.EntryKey;
                    if (known.ContainsEntryKey(key) || generatedKeys.Contains(key))
                    {
                        skippedExisting++;
                        continue;
                    }

                    wanted.Add(mapping);
                }

                if (wanted.Count == 0)
                {
                    continue;
                }

                string relativePath = string.IsNullOrEmpty(prefix) ? prototype.RelativeFilePath : prefix + "/" + prototype.RelativeFilePath;

                string block = BuildBlock(fluentId, wanted);
                FtlFileReadResult read = _reader.Read(relativePath, block);
                var expectedKeys = wanted.Select(w => w.Target!.EntryKey).ToHashSet(StringComparer.Ordinal);
                List<FtlEntry> parsed = read.Entries.Where(e => expectedKeys.Contains(e.EntryKey)).ToList();
                bool ok = read.File.SyntaxErrorCount == 0
                    && parsed.Count == expectedKeys.Count
                    && !read.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

                if (!ok)
                {
                    failedBlocks++;
                    string message = read.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Message
                        ?? "згенерований FTL-блок не розібрався";
                    diagnostics.Add(new PrototypeScanDiagnostic(
                        prototype.RelativeFilePath, prototype.Line,
                        $"Не вдалося перетворити прототип {prototype.Id} у ключ {fluentId}: {message}"));
                    continue;
                }

                foreach (FtlEntry entry in parsed)
                {
                    if (generatedKeys.Add(entry.EntryKey))
                    {
                        entries.Add(entry with { StartLine = prototype.Line, EndLine = prototype.Line });
                        generatedEntries++;
                    }
                }
            }
        }

        return new PrototypeConversionResult(
            entries,
            new PrototypeConversionSummary(
                prototypes, literalFields, referencedFields, generatedEntries,
                skippedExisting, unmappedFields, failedBlocks),
            diagnostics);
    }

    /// <summary>Будує один Fluent-блок: заголовок (якщо генерується name) і атрибути .desc/.suffix.</summary>
    private static string BuildBlock(string fluentId, List<PrototypeFieldMapping> fields)
    {
        var sb = new StringBuilder();
        PrototypeFieldMapping? message = fields.FirstOrDefault(f => f.Target!.Attribute is null);
        if (message is not null)
        {
            sb.Append(fluentId).Append(" = ").Append(Escape(message.Value)).Append('\n');
        }
        else
        {
            sb.Append(fluentId).Append(" =\n");
        }

        foreach (PrototypeFieldMapping field in fields.Where(f => f.Target!.Attribute is not null))
        {
            sb.Append("    .").Append(field.Target!.Attribute).Append(" = ").Append(Escape(field.Value)).Append('\n');
        }

        return sb.ToString();
    }

    /// <summary>
    /// Текст із YAML у безпечний Fluent-патерн: фігурні дужки екрануються як string literal,
    /// переноси YAML-рядків згортаються в пробіл (щоб рядок не став атрибутом чи варіантом).
    /// </summary>
    public static string Escape(string value)
    {
        string text = value.ReplaceLineEndings(" ").Trim();
        while (text.Contains("  ", StringComparison.Ordinal))
        {
            text = text.Replace("  ", " ", StringComparison.Ordinal);
        }

        return text
            .Replace("{", "{\"{\"}", StringComparison.Ordinal)
            .Replace("}", "{\"}\"}", StringComparison.Ordinal);
    }
}
