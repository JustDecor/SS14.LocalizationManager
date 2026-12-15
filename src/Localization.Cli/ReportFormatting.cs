using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Analysis;

namespace Localization.Cli;

internal static class ReportFormatting
{
    public const int ExitOk = 0;
    public const int ExitCompletedWithErrors = 1;
    public const int ExitUsage = 2;
    public const int ExitFailed = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string ToJson<T>(T value) => JsonSerializer.Serialize(value, JsonOptions);

    public static string FormatDiagnostic(FtlDiagnostic d)
    {
        string location = d.RelativeFilePath is null
            ? string.Empty
            : d.Line is null
                ? d.RelativeFilePath
                : d.Column is null
                    ? $"{d.RelativeFilePath}:{d.Line}"
                    : $"{d.RelativeFilePath}:{d.Line}:{d.Column}";
        string key = d.EntryKey is null ? string.Empty : $" [{d.EntryKey}]";
        return $"  {d.Severity.ToString().ToUpperInvariant(),-7} {d.Code} {location}{key} {d.Message}";
    }

    public static string FormatScanReport(FtlScanResult result, bool verbose, int diagnosticLimit = 50)
    {
        var sb = new StringBuilder();
        string title = result.Status switch
        {
            ScanStatus.Completed => "FTL SCAN COMPLETE",
            ScanStatus.CompletedWithErrors => "FTL SCAN COMPLETED WITH ERRORS",
            _ => "FTL SCAN FAILED",
        };
        sb.AppendLine(title);
        sb.AppendLine();

        FtlScanStatistics s = result.Statistics;
        AppendRow(sb, "Files scanned:", s.FilesScanned);
        AppendRow(sb, "Files with syntax errors:", s.FilesWithSyntaxErrors);
        AppendRow(sb, "Files failed to read:", s.FilesFailed);
        AppendRow(sb, "Message units:", s.MessageUnits);
        AppendRow(sb, "Term units:", s.TermUnits);
        AppendRow(sb, "Message attribute units:", s.MessageAttributeUnits);
        AppendRow(sb, "Term attribute units:", s.TermAttributeUnits);
        AppendRow(sb, "Total units:", s.TotalUnits);
        AppendRow(sb, "Multiline units:", s.MultilineUnits);
        AppendRow(sb, "Variables (distinct/unit):", s.VariableUsages);
        AppendRow(sb, "Selectors:", s.SelectorUsages);
        AppendRow(sb, "Syntax errors:", s.SyntaxErrors);
        foreach (KeyValuePair<string, int> kind in s.SyntaxErrorsByKind.OrderByDescending(k => k.Value).ThenBy(k => k.Key, StringComparer.Ordinal))
        {
            sb.AppendLine($"  {kind.Key,-28}{kind.Value.ToString(CultureInfo.InvariantCulture),8}");
        }

        AppendRow(sb, "Malformed '#' lines (FTL102):", s.MalformedComments);
        AppendRow(sb, "SS14 compat entries:", s.Ss14CompatEntries);
        AppendRow(sb, "Duplicate keys:", s.DuplicateKeys);
        AppendRow(sb, "Warnings:", s.Warnings);
        if (s.PrototypeDerivedUnits > 0 || s.PrototypeFilesFailed > 0 || s.PrototypeFailedBlocks > 0)
        {
            sb.AppendLine();
            AppendRow(sb, "Prototype-derived units:", s.PrototypeDerivedUnits);
            AppendRow(sb, "Prototype YAML files failed:", s.PrototypeFilesFailed);
            AppendRow(sb, "Prototype blocks failed:", s.PrototypeFailedBlocks);
        }

        if (result.FunctionUsage.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Functions used (* = not in the rule table):");
            foreach (KeyValuePair<string, int> usage in result.FunctionUsage.OrderByDescending(u => u.Value).ThenBy(u => u.Key, StringComparer.Ordinal))
            {
                string mark = FunctionRuleSet.Default.IsKnownFunction(usage.Key) ? " " : "*";
                sb.AppendLine($"  {mark} {usage.Key,-28}{usage.Value.ToString(CultureInfo.InvariantCulture),8}");
            }
        }

        List<FtlDiagnostic> shown = result.Diagnostics
            .Where(d => verbose || d.Severity != DiagnosticSeverity.Info)
            .ToList();
        if (shown.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(verbose ? "Diagnostics:" : "Diagnostics (errors and warnings; --verbose shows all):");
            foreach (FtlDiagnostic d in shown.Take(diagnosticLimit))
            {
                sb.AppendLine(FormatDiagnostic(d));
            }

            if (shown.Count > diagnosticLimit)
            {
                sb.AppendLine($"  ... and {shown.Count - diagnosticLimit} more. Use --format json for the full list.");
            }
        }

        return sb.ToString();
    }

    private static void AppendRow(StringBuilder sb, string label, int value) =>
        sb.AppendLine($"{label,-30}{value.ToString(CultureInfo.InvariantCulture),8}");
}
