using System.Globalization;
using System.Text;
using Localization.Core.Enums;
using Localization.RepositoryScanner.Configuration;
using Localization.RepositoryScanner.Git;
using Localization.RepositoryScanner.Matching;
using Localization.RepositoryScanner.Scanning;

namespace Localization.Cli;

internal static class RepositoryCommands
{
    private const string Usage =
        "Використання: localization repos compare --config <repositories.json> [--workdir <каталог>] [--source <назва>]... [--format text|json] [--output <файл>] [--details]\n"
        + RepositoryImportCommand.Usage;

    public static int Run(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        if (args.Positionals.Count == 1 && args.Positionals[0] == "import")
        {
            return RepositoryImportCommand.Run(args, output, error);
        }

        if (args.Positionals.Count != 1 || args.Positionals[0] != "compare" || string.IsNullOrWhiteSpace(args.GetValue("--config")))
        {
            error.WriteLine(Usage);
            return ReportFormatting.ExitUsage;
        }

        string format = args.GetValue("--format") ?? "text";
        if (format != "text" && format != "json")
        {
            error.WriteLine($"Невідомий формат '{format}'. Допустимо: text, json.");
            return ReportFormatting.ExitUsage;
        }

        RepositoryConfig config;
        try
        {
            config = RepositoryConfigLoader.Load(args.GetValue("--config")!);
        }
        catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
        {
            error.WriteLine(ex.Message);
            return ReportFormatting.ExitFailed;
        }

        string workDirectory = args.GetValue("--workdir") ?? Path.Combine(Directory.GetCurrentDirectory(), "work", "repos");
        var options = new ScanRunOptions { OnlySources = args.GetValues("--source").ToList() };
        var service = new RepositoryScanService(new GitClient());

        RepositoryScanReport report = service.RunAsync(config, workDirectory, options, CancellationToken.None).GetAwaiter().GetResult();

        string content;
        if (format == "json")
        {
            RepositoryScanReport toWrite = args.HasFlag("--details") ? report : WithoutDetails(report);
            content = ReportFormatting.ToJson(toWrite);
        }
        else
        {
            content = FormatText(report);
        }

        string? outputPath = args.GetValue("--output");
        if (outputPath is null)
        {
            output.Write(content);
        }
        else
        {
            File.WriteAllText(outputPath, content, new UTF8Encoding(false));
            output.WriteLine($"Report written to {outputPath}");
        }

        return report.Status switch
        {
            ScanStatus.Completed => ReportFormatting.ExitOk,
            ScanStatus.CompletedWithErrors => ReportFormatting.ExitCompletedWithErrors,
            _ => ReportFormatting.ExitFailed,
        };
    }

    private static RepositoryScanReport WithoutDetails(RepositoryScanReport report) =>
        report with
        {
            Sources = report.Sources
                .Select(s => s.Comparison is null
                    ? s
                    : s with { Comparison = s.Comparison with { Matches = Array.Empty<CandidateMatch>(), ExternalOnlyKeys = Array.Empty<string>() } })
                .ToList(),
        };

    public static string FormatText(RepositoryScanReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(report.Status switch
        {
            ScanStatus.Completed => "REPOSITORY COMPARE COMPLETE",
            ScanStatus.CompletedWithErrors => "REPOSITORY COMPARE COMPLETED WITH ERRORS",
            _ => "REPOSITORY COMPARE FAILED",
        });
        sb.AppendLine();
        AppendSource(sb, report.Main, "MAIN");
        foreach (SourceScanReport source in report.Sources)
        {
            sb.AppendLine();
            AppendSource(sb, source, "SOURCE");
        }

        if (report.Coverage is { } coverage)
        {
            sb.AppendLine();
            AppendCoverage(sb, coverage);
        }

        return sb.ToString();
    }

    private static void AppendCoverage(StringBuilder sb, CandidateCoverage c)
    {
        string Percent(int part) => c.MainUnits == 0
            ? "-"
            : (part * 100.0 / c.MainUnits).ToString("F1", CultureInfo.InvariantCulture) + "%";

        sb.AppendLine("[COVERAGE] unique keys across all compared sources (candidates only, not approved translations)");
        sb.AppendLine($"  Main en-US units:        {Num(c.MainUnits)}");
        sb.AppendLine($"  With >=1 usable:         {Num(c.WithUsableCandidate)}  ({Percent(c.WithUsableCandidate)})");
        sb.AppendLine($"  Without usable:          {Num(c.WithoutUsableCandidate)}  ({Percent(c.WithoutUsableCandidate)})");
        sb.AppendLine($"  Found in >=1 source:     {Num(c.WithAnyMatch)}  (any classification)");
        foreach (KeyValuePair<int, int> bucket in c.UsableBySourceCount.OrderBy(b => b.Key))
        {
            sb.AppendLine($"  Usable in exactly {bucket.Key} source(s): {Num(bucket.Value)}");
        }

        if (c.UniqueUsablePerSource.Count > 0)
        {
            sb.AppendLine("  Usable only in one source:");
            foreach (KeyValuePair<string, int> unique in c.UniqueUsablePerSource.OrderByDescending(u => u.Value).ThenBy(u => u.Key, StringComparer.Ordinal))
            {
                sb.AppendLine($"    {unique.Key,-28}{Num(unique.Value)}");
            }
        }
    }

    private static void AppendSource(StringBuilder sb, SourceScanReport s, string role)
    {
        sb.AppendLine($"[{role}] {s.Name}  ({s.Branch}, {s.LocalePath})");
        sb.AppendLine($"  Status:                 {s.Status}");
        sb.AppendLine($"  Commit:                 {s.CommitHash ?? "-"}");
        if (s.Error is not null)
        {
            sb.AppendLine($"  Error:                  {s.Error}");
        }

        if (s.Statistics is not null)
        {
            sb.AppendLine($"  Units read:             {Num(s.Statistics.TotalUnits)}  (syntax errors: {s.Statistics.SyntaxErrors}, duplicate keys: {s.Statistics.DuplicateKeys})");
            if (s.Statistics.SyntaxErrorsByKind.Count > 0)
            {
                string kinds = string.Join(", ", s.Statistics.SyntaxErrorsByKind
                    .OrderByDescending(k => k.Value)
                    .ThenBy(k => k.Key, StringComparer.Ordinal)
                    .Select(k => $"{k.Key} {Num(k.Value)}"));
                sb.AppendLine($"    errors by kind:       {kinds}");
            }

            if (s.Statistics.MalformedComments > 0)
            {
                sb.AppendLine($"  Malformed '#' lines:    {Num(s.Statistics.MalformedComments)}  (FTL102, not errors)");
            }
        }

        if (s.Prototypes is { } p)
        {
            if (p.Error is not null)
            {
                sb.AppendLine($"  Prototypes (YAML):      ERROR {p.Error}");
            }
            else
            {
                sb.AppendLine($"  Prototypes (YAML):      {Num(p.Prototypes)} in {Num(p.FilesScanned)} files");
                sb.AppendLine($"    derived FTL units:    {Num(p.GeneratedEntries)}  (already in FTL: {Num(p.SkippedExisting)})");
                sb.AppendLine($"    key references:       {Num(p.ReferencedFields)}  (unmapped literal fields: {Num(p.UnmappedFields)})");
            }
        }

        if (s.Comparison is { } c)
        {
            sb.AppendLine($"  Matched to main en-US:  {Num(c.Matched)} of {Num(c.SourceUnits)}");
            sb.AppendLine($"    usable candidates:    {Num(c.Usable)}");
            sb.AppendLine($"    identical to English: {Num(c.IdenticalToSource)}");
            sb.AppendLine($"    not translated:       {Num(c.NotTranslated)}");
            sb.AppendLine($"    structure errors:     {Num(c.WithStructureErrors)}");
            sb.AppendLine($"  Missing in this source: {Num(c.MissingInCandidate)}");
            sb.AppendLine($"  ExternalOnly (ignored): {Num(c.ExternalOnly)}");
        }
    }

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
