using System.Text;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;
using Localization.FtlReader.Extraction;

namespace Localization.Cli;

internal static class Commands
{
    public static int Scan(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        if (args.Positionals.Count != 1)
        {
            error.WriteLine("Використання: localization scan <шлях> [--format text|json] [--output <файл>] [--only <відносний шлях>]... [--summary-only] [--verbose]");
            return ReportFormatting.ExitUsage;
        }

        string? format = ParseFormat(args, error);
        if (format is null)
        {
            return ReportFormatting.ExitUsage;
        }

        var options = args.GetValues("--only").Count > 0 ? new FtlScanOptions { OnlyFiles = args.GetValues("--only") } : null;
        FtlScanResult result = new FtlScanner().Scan(args.Positionals[0], options);

        string content;
        if (format == "json")
        {
            FtlScanResult toWrite = args.HasFlag("--summary-only")
                ? result with { Entries = Array.Empty<FtlEntry>(), DuplicateEntries = Array.Empty<FtlEntry>() }
                : result;
            content = ReportFormatting.ToJson(toWrite);
        }
        else
        {
            content = ReportFormatting.FormatScanReport(result, args.HasFlag("--verbose"));
        }

        Emit(content, args.GetValue("--output"), output);
        return ExitCodeFor(result.Status);
    }

    public static int Inspect(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        string? id = args.GetValue("--id");
        if (args.Positionals.Count != 1 || string.IsNullOrWhiteSpace(id))
        {
            error.WriteLine("Використання: localization inspect <шлях> --id <FluentId>   (для term: --id -brand-name)");
            return ReportFormatting.ExitUsage;
        }

        FtlScanResult result = new FtlScanner().Scan(args.Positionals[0]);
        if (result.Status == ScanStatus.Failed)
        {
            output.Write(ReportFormatting.FormatScanReport(result, true));
            return ReportFormatting.ExitFailed;
        }

        bool wantsTerm = id.StartsWith('-');
        string bareId = wantsTerm ? id.Substring(1) : id;
        List<FtlEntry> matches = result.Entries
            .Where(e => e.FluentId == bareId)
            .Where(e => !wantsTerm || e.EntryKind == EntryKind.Term || e.EntryKind == EntryKind.TermAttribute)
            .ToList();

        if (matches.Count == 0)
        {
            error.WriteLine($"Запис '{id}' не знайдено.");
            return ReportFormatting.ExitCompletedWithErrors;
        }

        var sb = new StringBuilder();
        foreach (FtlEntry entry in matches)
        {
            sb.AppendLine($"== {entry.EntryKey}");
            sb.AppendLine($"Kind:        {entry.EntryKind}");
            sb.AppendLine($"File:        {entry.RelativeFilePath}:{entry.StartLine}-{entry.EndLine}");
            sb.AppendLine($"Tags:        {string.Join(", ", entry.Tags)}");
            sb.AppendLine($"Hash:        {entry.SourceHash}");
            sb.AppendLine($"Signature:   {entry.StructureSignature.ToCanonicalString()}");
            if (entry.GroupComment is not null)
            {
                sb.AppendLine($"Group:       {entry.GroupComment.Replace("\n", " / ")}");
            }

            if (entry.LeadingComments.Count > 0)
            {
                sb.AppendLine($"Comment:     {string.Join(" / ", entry.LeadingComments).Replace("\n", " / ")}");
            }

            sb.AppendLine("Raw source:");
            sb.AppendLine(Indent(entry.RawSource));
            sb.AppendLine("Source text:");
            sb.AppendLine(Indent(entry.SourceText));
            sb.AppendLine();
        }

        output.Write(sb.ToString());
        return ReportFormatting.ExitOk;
    }

    public static int Validate(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        string? against = args.GetValue("--against");
        if (args.Positionals.Count != 1 || string.IsNullOrWhiteSpace(against))
        {
            error.WriteLine("Використання: localization validate <шлях до перекладу> --against <шлях до en-US> [--format text|json] [--output <файл>] [--verbose]");
            return ReportFormatting.ExitUsage;
        }

        string? format = ParseFormat(args, error);
        if (format is null)
        {
            return ReportFormatting.ExitUsage;
        }

        var scanner = new FtlScanner();
        FtlScanResult translation = scanner.Scan(args.Positionals[0]);
        FtlScanResult source = scanner.Scan(against);
        if (translation.Status == ScanStatus.Failed || source.Status == ScanStatus.Failed)
        {
            output.Write(ReportFormatting.FormatScanReport(translation.Status == ScanStatus.Failed ? translation : source, true));
            return ReportFormatting.ExitFailed;
        }

        var sourceByKey = source.Entries.ToDictionary(e => e.EntryKey, StringComparer.Ordinal);
        var diagnostics = new List<FtlDiagnostic>();
        int matched = 0;
        int externalOnly = 0;
        var translatedKeys = new HashSet<string>(StringComparer.Ordinal);

        foreach (FtlEntry entry in translation.Entries)
        {
            if (sourceByKey.TryGetValue(entry.EntryKey, out FtlEntry? original))
            {
                matched++;
                translatedKeys.Add(entry.EntryKey);
                diagnostics.AddRange(StructureValidator.Validate(original, entry));
            }
            else
            {
                externalOnly++;
                diagnostics.Add(new FtlDiagnostic(
                    DiagnosticSeverity.Info,
                    FtlDiagnosticCodes.ExternalOnlyEntry,
                    "Ключа немає в англійському джерелі: не потрапляє до основного каталогу (ExternalOnly).",
                    entry.RelativeFilePath,
                    entry.StartLine > 0 ? entry.StartLine : null,
                    null,
                    entry.EntryKey));
            }
        }

        int missing = source.Entries.Count(e => !translatedKeys.Contains(e.EntryKey));
        int errors = diagnostics.Count(d => d.Severity == DiagnosticSeverity.Error);
        int warnings = diagnostics.Count(d => d.Severity == DiagnosticSeverity.Warning);
        bool syntaxProblems = translation.Status != ScanStatus.Completed || source.Status != ScanStatus.Completed;

        string content;
        if (format == "json")
        {
            content = ReportFormatting.ToJson(new
            {
                SourceUnits = source.Entries.Count,
                TranslationUnits = translation.Entries.Count,
                Matched = matched,
                MissingInTranslation = missing,
                ExternalOnly = externalOnly,
                Errors = errors,
                Warnings = warnings,
                SourceScanStatus = source.Status,
                TranslationScanStatus = translation.Status,
                Diagnostics = diagnostics,
            });
        }
        else
        {
            var sb = new StringBuilder();
            sb.AppendLine(errors == 0 ? "FTL VALIDATION COMPLETE" : "FTL VALIDATION FOUND ERRORS");
            sb.AppendLine();
            sb.AppendLine($"Source units (en):            {source.Entries.Count,8}");
            sb.AppendLine($"Translation units:            {translation.Entries.Count,8}");
            sb.AppendLine($"Matched by EntryKey:          {matched,8}");
            sb.AppendLine($"Missing in translation:       {missing,8}");
            sb.AppendLine($"External-only (not in en):    {externalOnly,8}");
            sb.AppendLine($"Errors:                       {errors,8}");
            sb.AppendLine($"Warnings:                     {warnings,8}");
            sb.AppendLine($"Source scan status:           {source.Status,8}");
            sb.AppendLine($"Translation scan status:      {translation.Status,8}");

            bool verbose = args.HasFlag("--verbose");
            List<FtlDiagnostic> shown = diagnostics.Where(d => verbose || d.Severity != DiagnosticSeverity.Info).ToList();
            if (shown.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(verbose ? "Diagnostics:" : "Diagnostics (errors and warnings; --verbose shows all):");
                foreach (FtlDiagnostic d in shown.Take(100))
                {
                    sb.AppendLine(ReportFormatting.FormatDiagnostic(d));
                }

                if (shown.Count > 100)
                {
                    sb.AppendLine($"  ... and {shown.Count - 100} more. Use --format json for the full list.");
                }
            }

            content = sb.ToString();
        }

        Emit(content, args.GetValue("--output"), output);
        return errors > 0 || syntaxProblems ? ReportFormatting.ExitCompletedWithErrors : ReportFormatting.ExitOk;
    }

    private static string? ParseFormat(CommandLineArguments args, TextWriter error)
    {
        string format = args.GetValue("--format") ?? "text";
        if (format != "text" && format != "json")
        {
            error.WriteLine($"Невідомий формат '{format}'. Допустимо: text, json.");
            return null;
        }

        return format;
    }

    private static void Emit(string content, string? outputPath, TextWriter output)
    {
        if (outputPath is null)
        {
            output.Write(content);
            return;
        }

        File.WriteAllText(outputPath, content, new UTF8Encoding(false));
        output.WriteLine($"Report written to {outputPath}");
    }

    private static int ExitCodeFor(ScanStatus status) => status switch
    {
        ScanStatus.Completed => ReportFormatting.ExitOk,
        ScanStatus.CompletedWithErrors => ReportFormatting.ExitCompletedWithErrors,
        _ => ReportFormatting.ExitFailed,
    };

    private static string Indent(string text) =>
        string.Join("\n", text.Split('\n').Select(line => "    " + line));
}
