using System.Globalization;
using System.Text;
using Localization.Core.Enums;
using Localization.Core.Models;
using Localization.FtlReader.Extraction;
using Localization.RepositoryScanner.Prototypes;

namespace Localization.Cli;

/// <summary>
/// <c>localization prototypes &lt;каталог&gt;</c>: показує, які стандартні FTL-ключі буде утворено з YAML-прототипів.
/// YAML-файли не змінюються; <c>--export</c> записує згенеровані FTL-блоки в окремий файл.
/// </summary>
internal static class PrototypeCommands
{
    public const string Usage =
        "Використання: localization prototypes <каталог Prototypes> [--against <каталог локалі>] [--export <файл.ftl>] [--format text|json] [--output <файл>]\n"
        + "            localization prototypes <каталог Prototypes> --icon <entry key> [--textures <каталог Textures>] — перевірити іконку для ключа запису";

    public static int Run(CommandLineArguments args, TextWriter output, TextWriter error)
    {
        if (args.Positionals.Count != 1)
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

        string directory = args.Positionals[0];
        if (!Directory.Exists(directory))
        {
            error.WriteLine($"Каталог прототипів не знайдено: {directory}");
            return ReportFormatting.ExitFailed;
        }

        if (args.GetValue("--icon") is { Length: > 0 } iconKey)
        {
            return CheckIcon(directory, iconKey, args.GetValue("--textures"), output, error);
        }

        KnownFluentKeys known;
        string? against = args.GetValue("--against");
        if (against is not null)
        {
            if (!Directory.Exists(against) && !File.Exists(against))
            {
                error.WriteLine($"Каталог локалі не знайдено: {against}");
                return ReportFormatting.ExitFailed;
            }

            FtlScanResult ftl = new FtlScanner().Scan(against);
            if (ftl.Status == ScanStatus.Failed)
            {
                output.Write(ReportFormatting.FormatScanReport(ftl, true));
                return ReportFormatting.ExitFailed;
            }

            known = KnownFluentKeys.FromEntries(ftl.Entries);
        }
        else
        {
            known = new KnownFluentKeys(Array.Empty<FtlEntry>());
        }

        PrototypeScanResult scan = new PrototypeScanner().Scan(directory);
        PrototypeConversionResult conversion = new PrototypeFtlConverter().Convert(scan, known);

        if (args.GetValue("--export") is { Length: > 0 } exportPath)
        {
            var blocks = new List<string>();
            var seenBlocks = new HashSet<string>(StringComparer.Ordinal);
            foreach (FtlEntry entry in conversion.Entries)
            {
                string block = entry.EntryRawSource.TrimEnd();
                if (block.Length > 0 && seenBlocks.Add(block))
                {
                    blocks.Add(block);
                }
            }

            string content = blocks.Count == 0 ? string.Empty : string.Join("\n\n", blocks) + "\n";
            File.WriteAllText(exportPath, content, new UTF8Encoding(false));
            output.WriteLine($"Generated FTL written to {exportPath} ({blocks.Count} blocks)");
        }

        string report = format == "json"
            ? ReportFormatting.ToJson(new
            {
                FilesScanned = scan.FilesScanned,
                FilesFailed = scan.FilesFailed,
                Prototypes = scan.Prototypes.Count,
                Summary = conversion.Summary,
                Diagnostics = conversion.Diagnostics,
                Entries = conversion.Entries.Select(e => new
                {
                    e.EntryKey,
                    e.SourceText,
                    e.RelativeFilePath,
                    e.StartLine,
                }),
            })
            : FormatText(scan, conversion);

        Emit(report, args.GetValue("--output"), output);
        return scan.FilesFailed > 0 || conversion.Summary.FailedBlocks > 0
            ? ReportFormatting.ExitCompletedWithErrors
            : ReportFormatting.ExitOk;
    }

    private static int CheckIcon(string prototypesDirectory, string entryKey, string? texturesDirectory, TextWriter output, TextWriter error)
    {
        string textures = texturesDirectory is { Length: > 0 }
            ? texturesDirectory
            : Path.GetFullPath(Path.Combine(prototypesDirectory, "..", "Textures"));
        if (!Directory.Exists(textures) && PrototypeIconCatalog.FindGitRoot(textures) is null)
        {
            error.WriteLine($"Каталог текстур не знайдено: {textures}");
            error.WriteLine("Вкажіть --textures <каталог Textures> або GAME_RESOURCES_PATH з повними Textures (або git-копію, з якої Textures підтягуються на вимогу).");
            return ReportFormatting.ExitFailed;
        }

        PrototypeIconCatalog catalog = PrototypeIconCatalog.Load(prototypesDirectory, textures);
        PrototypeIcon? icon = catalog.ResolveForEntryKey(entryKey);
        if (icon is null)
        {
            output.WriteLine($"ICON NOT FOUND: {entryKey} (prototypes: {prototypesDirectory}, textures: {textures})");
            return ReportFormatting.ExitFailed;
        }

        output.WriteLine($"ICON: {entryKey} -> {icon.RelativePath} (prototype: {icon.PrototypeId}, state: {icon.State})");
        return ReportFormatting.ExitOk;
    }

    private static string FormatText(PrototypeScanResult scan, PrototypeConversionResult conversion)
    {
        var sb = new StringBuilder();
        sb.AppendLine(scan.FilesFailed > 0 || conversion.Summary.FailedBlocks > 0
            ? "PROTOTYPES CONVERTED WITH ERRORS"
            : "PROTOTYPES CONVERTED");
        sb.AppendLine();
        sb.AppendLine($"YAML files scanned:          {scan.FilesScanned.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"YAML files failed:           {scan.FilesFailed.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Prototypes:                  {scan.Prototypes.Count.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Literal fields:              {conversion.Summary.LiteralFields.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Key references (skipped):    {conversion.Summary.ReferencedFields.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Generated FTL units:         {conversion.Summary.GeneratedEntries.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Already in FTL (skipped):    {conversion.Summary.SkippedExisting.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Unmapped literal fields:     {conversion.Summary.UnmappedFields.ToString(CultureInfo.InvariantCulture),8}");
        sb.AppendLine($"Failed blocks:               {conversion.Summary.FailedBlocks.ToString(CultureInfo.InvariantCulture),8}");

        if (conversion.Diagnostics.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Diagnostics:");
            foreach (PrototypeScanDiagnostic diagnostic in conversion.Diagnostics.Take(50))
            {
                sb.AppendLine($"  {diagnostic.RelativeFilePath}:{diagnostic.Line?.ToString(CultureInfo.InvariantCulture) ?? "-"} {diagnostic.Message}");
            }

            if (conversion.Diagnostics.Count > 50)
            {
                sb.AppendLine($"  ... and {conversion.Diagnostics.Count - 50} more. Use --format json.");
            }
        }

        if (conversion.Entries.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Generated keys (first 50):");
            foreach (FtlEntry entry in conversion.Entries.Take(50))
            {
                sb.AppendLine($"  {entry.EntryKey}  ({entry.RelativeFilePath}:{entry.StartLine})");
            }

            if (conversion.Entries.Count > 50)
            {
                sb.AppendLine($"  ... and {conversion.Entries.Count - 50} more.");
            }
        }

        return sb.ToString();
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
}
